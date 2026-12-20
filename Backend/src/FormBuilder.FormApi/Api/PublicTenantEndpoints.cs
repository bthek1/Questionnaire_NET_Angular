using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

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
            if (!await http.RequestServices.GetRequiredService<RegistryDbContext>().Tenants.AnyAsync(x => x.Id == id, http.RequestAborted))
            {
                await ApiResults.NotFound("Organisation").ExecuteAsync(http);
                return;
            }
            tenant.Set(id);
        }
        else if (!http.User.IsVisitor()) tenant.Set(http.User.TenantId());

        var provisioner = http.RequestServices.GetRequiredService<TenantProvisioner>();
        var registry = http.RequestServices.GetRequiredService<RegistryDbContext>();
        if (UsesTenantDatabase(http.GetEndpoint()) && !await provisioner.IsReadyAsync(tenant.Id, registry, http.RequestAborted))
        {
            // A tenant in the URL is known already. One from the session may be new.
            if (http.GetRouteValue(RouteKey) is null) await provisioner.RegisterAsync(tenant.Id, registry, http.RequestAborted);
            provisioner.Wake();
            await ApiResults.SettingUp().ExecuteAsync(http);
            return;
        }
        await next(http);
    });

    // A handler that takes a TenantDbContext, or the CommandDispatcher, whose handlers take one.
    // The others, such as `me`, work without the database.
    private static bool UsesTenantDatabase(Endpoint? endpoint) =>
        endpoint?.Metadata.GetMetadata<MethodInfo>()?.GetParameters()
            .Any(p => p.ParameterType == typeof(TenantDbContext) || p.ParameterType == typeof(CommandDispatcher)) is true;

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
        // For /take/:token and /take-battery/:token. Answers only someone who may open the
        // form or battery, so it does not tell that a private one exists.
        app.MapGet("/api/share-links/{token:guid}", async Task<Results<Ok<ShareLinkDto>, ProblemHttpResult>> (Guid token, ClaimsPrincipal user, RegistryDbContext catalog, IServiceScopeFactory scopes) =>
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
