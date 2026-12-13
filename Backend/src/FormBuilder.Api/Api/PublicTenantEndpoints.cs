using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

// Name: null when it is an email address, which a tenant has until it is renamed.
public record PublicTenantDto(Guid Id, string? Name);

// The tenant of a share link from before the link named it.
public record ShareLinkDto(Guid TenantId);

// Public endpoints name their tenant in the URL: /api/tenants/{tenant}/... Owner endpoints
// never do, they take it from the session.
public static class PublicTenantEndpoints
{
    private const string RouteKey = "tenant";

    // Every public endpoint starts here. Nothing lists the tenants, so an id is only known
    // from a link.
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

    public static void MapPublicTenantEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapTenantGroup("").WithTags("Public")
            .MapGet("", async Task<Ok<PublicTenantDto>> (CurrentTenant tenant, CatalogDbContext db) =>
            {
                var name = await db.Tenants.Where(x => x.Id == tenant.Id).Select(x => x.Name).SingleAsync();
                return TypedResults.Ok(new PublicTenantDto(tenant.Id, name.Contains('@') ? null : name));
            })
            .WithName("GetPublicTenant")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // For /take/:token and /take-battery/:token. Answers only someone who may open the
        // form or battery, so it does not tell that a private one exists.
        app.MapGet("/api/share-links/{token:guid}", async Task<Results<Ok<ShareLinkDto>, ProblemHttpResult>> (Guid token, ClaimsPrincipal user, IServiceScopeFactory scopes, IConfiguration config) =>
        {
            if (await TenantOfOldLink(token, scopes, config) is not { } tenant) return ApiResults.NotFound("Share link");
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

    private static async Task<Guid?> TenantOfOldLink(Guid token, IServiceScopeFactory scopes, IConfiguration config)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (Database.IsSplit(config))
            return await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().OldShareLinks
                .Where(x => x.Token == token).Select(x => (Guid?)x.TenantId).FirstOrDefaultAsync();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Forms.Where(x => x.ShareToken == token).Select(x => x.FormType.TenantId)
            .Concat(db.Batteries.Where(x => x.ShareToken == token).Select(x => x.BatteryType.TenantId))
            .FirstOrDefaultAsync();
    }
}
