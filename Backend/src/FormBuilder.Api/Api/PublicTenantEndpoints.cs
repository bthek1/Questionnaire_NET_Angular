using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

// Forms, Batteries: how many its public page lists. Never the name: only the users of a tenant see it.
public record PublicTenantDto(Guid Id, int Forms, int Batteries);

// The tenant of a share link from before the link named it.
public record ShareLinkDto(Guid TenantId);

// Public endpoints name their tenant in the URL: /api/tenants/{tenant}/... Owner endpoints
// never do, they take it from the session.
public static class PublicTenantEndpoints
{
    private const string RouteKey = "tenant";

    // Every public endpoint about one tenant starts here.
    public static RouteGroupBuilder MapTenantGroup(this IEndpointRouteBuilder app, string path) =>
        app.MapGroup($"/api/tenants/{{{RouteKey}:guid}}{path}");

    // Middleware, not an endpoint filter: a filter runs after the handler's services are made.
    public static void UseCurrentTenant(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        var tenant = http.RequestServices.GetRequiredService<CurrentTenant>();
        if (http.GetRouteValue(RouteKey) is string route)
        {
            var id = Guid.Parse(route);
            var catalog = http.RequestServices.GetRequiredService<CatalogDbContext>();
            if (!await catalog.Tenants.AnyAsync(x => x.Id == id, http.RequestAborted))
            {
                await ApiResults.NotFound("Organisation").ExecuteAsync(http);
                return;
            }
            tenant.Set(id);
        }
        else if (!http.User.IsVisitor()) tenant.Set(http.User.TenantId());

        if (UsesTenantDatabase(http.GetEndpoint())
            && !await http.RequestServices.GetRequiredService<TenantProvisioner>()
                .IsReadyAsync(tenant.Id, http.RequestServices.GetRequiredService<CatalogDbContext>(), http.RequestAborted))
        {
            await ApiResults.SettingUp().ExecuteAsync(http);
            return;
        }
        await next(http);
    });

    // A handler that takes a TenantDbContext. The others, such as `me`, work without the database.
    private static bool UsesTenantDatabase(Endpoint? endpoint) =>
        endpoint?.Metadata.GetMetadata<MethodInfo>()?.GetParameters().Any(p => p.ParameterType == typeof(TenantDbContext)) is true;

    // The OpenAPI generator describes only the route values that a handler binds.
    public static Task DescribeTenant(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken _)
    {
        if (context.Description.RelativePath?.Contains($"{{{RouteKey}:") is true)
        {
            operation.Parameters ??= [];
            operation.Parameters.Insert(0, new OpenApiParameter
            {
                Name = RouteKey,
                In = ParameterLocation.Path,
                Required = true,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
            });
        }
        return Task.CompletedTask;
    }

    // The tenants with a public form, oldest first. It visits the database of every tenant.
    private static async Task<Ok<List<PublicTenantDto>>> ListTenants(
        CatalogDbContext catalog, IServiceScopeFactory scopes, ILoggerFactory logs, CancellationToken ct)
    {
        var found = new List<PublicTenantDto>();
        foreach (var id in await catalog.Tenants.Where(x => x.ProvisionedAt != null).OrderBy(x => x.CreatedAt).Select(x => x.Id).ToListAsync(ct))
        {
            try
            {
                await using var scope = scopes.CreateTenantScope(id);
                var db = scope.GetBackgroundDb();
                if (await db.Forms.PublicIn(id).CountAsync(ct) is var forms and > 0)
                    found.Add(new(id, forms, await db.Batteries.PublicIn(id).CountAsync(ct)));
            }
            // One broken database must not hide the other tenants.
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logs.CreateLogger(typeof(PublicTenantEndpoints)).LogWarning("Left {Database} out of the public list: {Reason}", Database.TenantName(id), e.Message);
            }
        }
        return TypedResults.Ok(found);
    }

    public static void MapPublicTenantEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/tenants", ListTenants)
            .WithTags("Public")
            .WithName("ListPublicTenants")
            .AllowAnonymous()
            // Anyone can call it, and each run opens a connection per tenant. Without the query and
            // the host in the key, a caller cannot get past the cache. A session always does.
            .CacheOutput(p => p.Expire(TimeSpan.FromSeconds(10)).SetVaryByQuery([]).SetVaryByHost(false));

        // For /take/:token and /take-battery/:token. Answers only someone who may open the
        // form or battery, so it does not tell that a private one exists.
        app.MapGet("/api/share-links/{token:guid}", async Task<Results<Ok<ShareLinkDto>, ProblemHttpResult>> (Guid token, ClaimsPrincipal user, CatalogDbContext catalog, IServiceScopeFactory scopes) =>
        {
            if (await catalog.OldShareLinks.FindAsync(token) is not { TenantId: var tenant }) return ApiResults.NotFound("Share link");
            // Its own scope: the session may be of another tenant.
            await using var scope = scopes.CreateTenantScope(tenant);
            var db = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
            return await db.Forms.ReachableIn(tenant, user).AnyAsync(x => x.ShareToken == token)
                || await db.Batteries.ReachableIn(tenant, user).AnyAsync(x => x.ShareToken == token)
                ? TypedResults.Ok(new ShareLinkDto(tenant))
                : ApiResults.NotFound("Share link");
        })
            .WithTags("Public")
            .WithName("GetShareLink")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }
}
