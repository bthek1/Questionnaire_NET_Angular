using Autofac;

namespace FormBuilder.FormApi.Commands;

public sealed class CommandModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<CommandDispatcher>().InstancePerLifetimeScope();
        builder.RegisterType<CommandMetrics>().SingleInstance();

        // The first one registered runs outermost.
        builder.RegisterGeneric(typeof(CommandLogging<,>)).As(typeof(ICommandBehavior<,>)).InstancePerLifetimeScope();
        builder.RegisterGeneric(typeof(CommandAudit<,>)).As(typeof(ICommandBehavior<,>)).InstancePerLifetimeScope();
        builder.RegisterType<AuditCollector>().InstancePerLifetimeScope();
        builder.RegisterType<AuditInterceptor>().InstancePerLifetimeScope();

        // By interface, not by class name, so a rename changes nothing.
        builder.RegisterAssemblyTypes(ThisAssembly).AsClosedTypesOf(typeof(ICommandHandler<,>)).InstancePerLifetimeScope();
    }
}
