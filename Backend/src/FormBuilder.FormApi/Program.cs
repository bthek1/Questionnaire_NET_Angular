using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using FormBuilder.FormApi;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;
using FormBuilder.FormApi.Pdf;

ResponsePdf.Configure();

// FormApi (issue #23): forms, batteries, tenant databases, live updates and the outbox. It has no
// users, no passwords and no email addresses: it knows a user only from the access token that
// AuthApi signs. The proxy sends it every URL under /api except /api/auth.
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApiDefaults(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<VisitorIdentity>();
builder.Services.AddScoped<CurrentTenant>();
builder.Services.AddCommands();
builder.Services.AddSingleton<EveryTenant>();
builder.Services.AddLiveSignals(builder.Configuration);
builder.Services.AddDbContext<RegistryDbContext>((sp, options) =>
    options.UseNpgsql(Database.ConnectionString(sp.GetRequiredService<IConfiguration>())));
builder.Services.AddDbContext<TenantDbContext>((sp, options) =>
    // `dotnet ef` builds the options of every context, outside a request. It finds the tenant
    // model through TenantDbContextDesignFactory.
    options.UseNpgsql(Database.TenantConnectionString(sp.GetRequiredService<IConfiguration>(), EF.IsDesignTime ? Guid.Empty : sp.GetRequiredService<CurrentTenant>().Id))
        // EF logs an error when it finds that a new tenant has no database yet. A real failure also throws.
        .ConfigureWarnings(w => w.Log((RelationalEventId.ConnectionError, LogLevel.Debug)))
        .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
builder.Services.AddSingleton<TenantProvisioner>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TenantProvisioner>());
builder.Services.AddValidation();
builder.Services.AddOpenApi(o => o
    .AddSchemaTransformer(ApiJson.DescribeJsonElement)
    .AddOperationTransformer(ApiJson.CamelCaseQueryNames)
    .AddOperationTransformer(PublicTenantEndpoints.DescribeTenant));
builder.Services.AddVisitorLimits();
builder.Services.AddAccessTokens(builder.Configuration);

var app = builder.Build();

if (await Cli.RunAsync(args, app.Services, Console.In, Console.Out) is { } exitCode)
{
    Environment.ExitCode = exitCode;
    return;
}

app.UseApiDefaults();
app.UseAuthentication();
app.UseAccessTokenCheck();
app.UseAuthorization();
app.UseRateLimiter();
app.UseCurrentTenant();
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
app.MapHealth("/api/health", "Health");
app.MapPublicTenantEndpoints();
app.MapPublicListEndpoints();
app.MapFormTypeEndpoints();
app.MapFormEndpoints();
app.MapFormEventEndpoints();
app.MapFormStreamEndpoints();
app.MapFormActivityEndpoints();
app.MapBatteryTypeEndpoints();
app.MapBatteryEndpoints();
app.MapBrokerEndpoints();
app.MapCommandLogEndpoints();

app.Run();

public partial class Program;
