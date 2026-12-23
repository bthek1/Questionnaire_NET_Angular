using Autofac;
using Autofac.Core;
using Autofac.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using FormBuilder.AuthApi;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Messaging;

namespace FormBuilder.Tests;

// The scope check that Autofac does not have (Containers.ValidateScopes).
public class ScopeValidationTests
{
    private sealed class HoldsTenant(CurrentTenant tenant)
    {
        public CurrentTenant Tenant => tenant;
    }

    private static IContainer Build(Action<IServiceCollection>? services = null, Action<ContainerBuilder>? module = null)
    {
        var collection = new ServiceCollection();
        services?.Invoke(collection);
        var builder = new ContainerBuilder();
        builder.ValidateScopes();
        builder.Populate(collection);
        module?.Invoke(builder);
        return builder.Build();
    }

    public static TheoryData<string> Places => ["collection", "module"];

    private static IContainer WithTenant(string place) => place == "collection"
        ? Build(s => s.AddScoped<CurrentTenant>().AddSingleton<HoldsTenant>())
        : Build(module: b =>
        {
            b.RegisterType<CurrentTenant>().InstancePerLifetimeScope();
            b.RegisterType<HoldsTenant>().SingleInstance();
        });

    private static void AssertRefused(Action resolve)
    {
        // Autofac wraps an error from the constructor arguments.
        var e = Assert.ThrowsAny<Exception>(resolve).GetBaseException();
        Assert.Equal($"The scoped service {typeof(CurrentTenant)} was resolved from the root scope. Does a singleton hold it?", e.Message);
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void A_singleton_cannot_hold_a_scoped_service(string place)
    {
        using var container = WithTenant(place);
        using var scope = container.BeginLifetimeScope();
        AssertRefused(() => scope.Resolve<HoldsTenant>());
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void The_root_scope_gives_no_scoped_service_and_a_child_scope_does(string place)
    {
        using var container = WithTenant(place);
        AssertRefused(() => container.Resolve<CurrentTenant>());

        using var scope = container.BeginLifetimeScope();
        Assert.Same(scope.Resolve<CurrentTenant>(), scope.Resolve<CurrentTenant>());
    }
}

public class ContainerTests(PostgresFixture fx) : ApiTest(fx)
{
    [Fact]
    public void Both_APIs_run_on_Autofac_with_the_scope_check()
    {
        Assert.IsType<AutofacServiceProvider>(Fx.Hosts.Form.Services);
        Assert.IsType<AutofacServiceProvider>(Fx.Hosts.Auth.Services);
        Assert.Throws<InvalidOperationException>(() => Fx.Hosts.Form.Services.GetRequiredService<CurrentTenant>());
        Assert.Throws<InvalidOperationException>(() => Fx.Hosts.Auth.Services.GetRequiredService<SigningKeys>());
    }

    // Autofac finds a missing dependency only when a request needs the service. This finds it here.
    [Theory]
    [InlineData("", "")]
    [InlineData("amqp://localhost:1", "smtp://localhost:1")]
    public async Task Every_service_of_the_project_resolves(string rabbitMq, string smtp)
    {
        await using var hosts = Fx.Hosts.WithWebHostBuilder(b => b.UseSetting("RABBITMQ_URL", rabbitMq).UseSetting("SMTP_URL", smtp));

        using var form = hosts.Form.Services.GetRequiredService<IServiceScopeFactory>().CreateTenantScope(PostgresFixture.TenantId);
        var formServices = ResolveAll(form.ServiceProvider);
        using var auth = hosts.Auth.Services.CreateScope();
        var authServices = ResolveAll(auth.ServiceProvider);

        // The list is not empty by accident, and follows the settings.
        Assert.Contains(typeof(TenantDbContext), formServices);
        Assert.Contains(typeof(ICommandHandler<FormApi.Commands.Forms.SubmitForm, FormApi.Api.FormDto>), formServices);
        Assert.Contains(typeof(IOwnerMailer), authServices);
        Assert.Equal(rabbitMq != "", formServices.Contains(typeof(OutboxDispatcher)));
        Assert.Equal(rabbitMq != "", authServices.Contains(typeof(OwnerEmailWorker)));
    }

    private static HashSet<Type> ResolveAll(IServiceProvider services)
    {
        var scope = services.GetRequiredService<ILifetimeScope>();
        var types = scope.ComponentRegistry.Registrations
            .Where(r => r.Activator.LimitType is { ContainsGenericParameters: false } t && t.Namespace?.StartsWith("FormBuilder.") is true)
            .SelectMany(r => r.Services.OfType<TypedService>().Select(s => s.ServiceType))
            .ToHashSet();
        Assert.All(types, t => Assert.NotNull(scope.Resolve(t)));
        return types;
    }
}
