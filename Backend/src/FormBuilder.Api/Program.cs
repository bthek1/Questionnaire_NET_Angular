using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using FormBuilder.Api;
using FormBuilder.Api.Api;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;
using FormBuilder.Api.Live;
using FormBuilder.Api.Pdf;

ResponsePdf.Configure();

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<VisitorIdentity>();
builder.Services.AddScoped<CurrentTenant>();
builder.Services.AddSingleton<EveryTenant>();
builder.Services.AddLiveSignals(builder.Configuration);
builder.Services.AddDbContext<RegistryDbContext>((sp, options) =>
    options.UseNpgsql(Database.ConnectionString(sp.GetRequiredService<IConfiguration>())));
builder.Services.AddDbContext<CatalogDbContext>((sp, options) =>
    options.UseNpgsql(Database.ConnectionString(sp.GetRequiredService<IConfiguration>())));
builder.Services.AddDbContext<TenantDbContext>((sp, options) =>
    // `dotnet ef` builds the options of every context, outside a request. It finds the tenant
    // model through TenantDbContextDesignFactory.
    options.UseNpgsql(Database.TenantConnectionString(sp.GetRequiredService<IConfiguration>(), EF.IsDesignTime ? Guid.Empty : sp.GetRequiredService<CurrentTenant>().Id))
        // EF logs an error when it finds that a new tenant has no database yet. A real failure also throws.
        .ConfigureWarnings(w => w.Log((RelationalEventId.ConnectionError, LogLevel.Debug))));
builder.Services.AddSingleton<TenantProvisioner>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TenantProvisioner>());
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ApiJson.CamelCaseErrorKeys);
builder.Services.AddValidation();
builder.Services.AddOpenApi(o => o
    .AddSchemaTransformer(ApiJson.DescribeJsonElement)
    .AddOperationTransformer(ApiJson.CamelCaseQueryNames)
    .AddOperationTransformer(PublicTenantEndpoints.DescribeTenant));
builder.Services.ConfigureHttpJsonOptions(o => ApiJson.Configure(o.SerializerOptions));
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins((builder.Configuration["CORS_ALLOWED_ORIGINS"] ?? "http://localhost:4200").Split(','))
    .AllowAnyHeader()
    .AllowAnyMethod()));
builder.Services.AddRateLimitProblem();
builder.Services.AddVisitorLimits();
builder.Services.AddAppAuth(builder.Configuration, builder.Environment);

var app = builder.Build();

if (await Cli.RunAsync(args, app.Services, Console.In, Console.Out) is { } exitCode)
{
    Environment.ExitCode = exitCode;
    return;
}

// Development throws BadHttpRequestException for an unreadable body; keep its 400.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = e => e is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError,
});
app.UseStatusCodePages();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseCurrentTenant();
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
app.MapGet("/api/health", () => new HealthDto("ok")).WithName("Health").AllowAnonymous();
app.MapAuthEndpoints();
app.MapTenantEndpoints();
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

app.Run();

public partial class Program;
