---
applyTo: "Backend/src/**/*Module.cs,Backend/src/**/*Setup.cs,Backend/src/**/Program.cs,Backend/src/FormBuilder.Common/Containers.cs,Backend/tests/FormBuilder.Tests/ContainerTests.cs"
description: "Use when registering a service, changing its lifetime, adding an Autofac module, or replacing a service in a test."
---

# Dependency injection

Autofac is the container of both APIs. The modules and the two checks are described in [Backend/README.md](../../Backend/README.md#dependency-injection).

## Rules

- **The project's own services go in a module**: `CommandModule`, `DataModule` or `LiveModule` in FormApi, `AuthModule` in AuthApi. A new module goes in the `UseAutofac(...)` call of `Program.cs`.
- **Framework registrations stay in `IServiceCollection`**: `AddDbContext`, `AddHttpClient`, options, and every hosted service (`AddRabbitMqService`, `AddHostedService`). Hosted services start in the order of registration, and those of a module would start after the web server.
- **State the lifetime.** Autofac's default is a new instance each time.

  | Built-in | Autofac |
  |---|---|
  | `AddScoped` | `InstancePerLifetimeScope()` |
  | `AddSingleton` | `SingleInstance()` |
  | `AddTransient` | `InstancePerDependency()` |

- **A singleton never holds a scoped service.** It takes `IServiceScopeFactory` and opens a scope (`CreateTenantScope` for tenant data). `ValidateScopes` throws otherwise, in Development and in the tests.
- **A module wins over `ConfigureTestServices`**, because it registers later. A service that a test replaces stays in `IServiceCollection` (`TimeProvider`), or the module adds `PreserveExistingDefaults()` (`IOwnerMailer`).
- **Scan only for `ICommandHandler<,>`**, by interface. Scanning by class name would let a rename change what is registered.
- **No Autofac types outside modules, `Containers.cs` and tests.** Other code uses constructor injection, `IServiceProvider` or `IServiceScopeFactory`.
- Do not add other Autofac packages, interceptors or property injection. Code around a handler is an `ICommandBehavior`.
