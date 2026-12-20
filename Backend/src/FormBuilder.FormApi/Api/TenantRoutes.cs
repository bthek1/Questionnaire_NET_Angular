using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// Public endpoints name their tenant in the URL: /api/tenants/{tenant}/... Owner endpoints
// never do, they take it from the session.
public static class TenantRoutes
{
    private const string RouteKey = "tenant";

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

    // An action that takes a TenantDbContext, or the CommandDispatcher, whose handlers take one.
    // The others, such as health, work without the database.
    private static bool UsesTenantDatabase(Endpoint? endpoint) =>
        endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>()?.MethodInfo.GetParameters()
            .Any(p => p.ParameterType == typeof(TenantDbContext) || p.ParameterType == typeof(CommandDispatcher)) is true;

    // For a Minimal API endpoint the OpenAPI generator describes only the route values that its
    // handler binds. For an action it adds the others itself, after the bound ones. Either way the
    // tenant goes first.
    public static Task DescribeTenant(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken _)
    {
        if (context.Description.RelativePath?.Contains($"{{{RouteKey}") is true)
        {
            operation.Parameters ??= [];
            foreach (var added in operation.Parameters.Where(p => p.Name == RouteKey && p.In == ParameterLocation.Path).ToList())
                operation.Parameters.Remove(added);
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
}
