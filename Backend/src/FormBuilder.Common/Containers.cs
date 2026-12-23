using Autofac;
using Autofac.Core;
using Autofac.Core.Lifetime;
using Autofac.Core.Resolving.Pipeline;
using Autofac.Extensions.DependencyInjection;

namespace FormBuilder.Common;

// Autofac is the container of both APIs (issue #30).
public static class Containers
{
    // The modules hold the services of the project. What a framework extension method registers
    // (AddDbContext, AddHttpClient, AddHostedService, ...) stays in the IServiceCollection.
    public static void UseAutofac(this IHostBuilder host, params IModule[] modules) =>
        host.UseServiceProviderFactory(ctx => new AutofacServiceProviderFactory(builder =>
        {
            if (ctx.HostingEnvironment.IsDevelopment()) builder.ValidateScopes();
            foreach (var module in modules) builder.RegisterModule(module);
        }));

    /// <summary>
    /// Makes a scoped service throw when it comes from the root scope: asked for there, or held by
    /// a singleton. Autofac alone hands it out, and a CurrentTenant shared that way would mix the
    /// data of two tenants. The built-in container has the same check, also in Development only.
    /// </summary>
    public static void ValidateScopes(this ContainerBuilder builder) =>
        builder.ComponentRegistryBuilder.Registered += (_, e) =>
        {
            var registration = e.ComponentRegistration;
            var service = registration.Activator.LimitType;
            // Autofac registers its own ILifetimeScope as scoped, and the root scope is a valid one.
            if (registration.Lifetime is not CurrentScopeLifetime || registration.Sharing != InstanceSharing.Shared
                || service.Namespace?.StartsWith("Autofac") is true) return;

            registration.PipelineBuilding += (_, pipeline) => pipeline.Use(
                nameof(ValidateScopes), PipelinePhase.RegistrationPipelineStart, (ctx, next) =>
                {
                    if (Equals(ctx.ActivationScope.Tag, LifetimeScope.RootTag))
                        throw new InvalidOperationException(
                            $"The scoped service {service} was resolved from the root scope. Does a singleton hold it?");
                    next(ctx);
                });
        };
}
