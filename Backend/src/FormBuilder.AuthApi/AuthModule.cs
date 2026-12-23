using Autofac;
using Microsoft.AspNetCore.Identity;

namespace FormBuilder.AuthApi;

public sealed class AuthModule(IConfiguration config) : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<SigningKeys>().InstancePerLifetimeScope();
        builder.RegisterType<DevMailbox>().SingleInstance();
        if (string.IsNullOrEmpty(config["SMTP_URL"])) RegisterMailer<LoggingEmailSender>(builder);
        else RegisterMailer<SmtpEmailSender>(builder);
    }

    private static void RegisterMailer<T>(ContainerBuilder builder) where T : IEmailSender<AppUser>, IOwnerMailer
    {
        builder.RegisterType<T>().As<IEmailSender<AppUser>>().InstancePerDependency();
        // A module registers after the IServiceCollection and would win over the mailer of a test.
        builder.RegisterType<T>().As<IOwnerMailer>().InstancePerDependency().PreserveExistingDefaults();
    }
}
