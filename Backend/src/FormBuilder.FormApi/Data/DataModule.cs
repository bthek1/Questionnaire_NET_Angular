using Autofac;
using FormBuilder.FormApi.Api;

namespace FormBuilder.FormApi.Data;

// The DbContexts and TenantProvisioner, a hosted service, are in Program.cs.
public sealed class DataModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<CurrentTenant>().InstancePerLifetimeScope();
        builder.RegisterType<VisitorIdentity>().InstancePerLifetimeScope();
        builder.RegisterType<EveryTenant>().SingleInstance();
    }
}
