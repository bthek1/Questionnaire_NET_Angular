using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Api;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;
using FormBuilder.Api.Json;
using FormBuilder.Api.Pdf;

ResponsePdf.Configure();

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseNpgsql(Database.ConnectionString(sp.GetRequiredService<IConfiguration>())));
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ApiJson.CamelCaseErrorKeys);
builder.Services.AddValidation();
builder.Services.AddOpenApi(o => o.AddSchemaTransformer(ApiJson.DescribeJsonElement));
builder.Services.ConfigureHttpJsonOptions(o => ApiJson.Configure(o.SerializerOptions));
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins((builder.Configuration["CORS_ALLOWED_ORIGINS"] ?? "http://localhost:4200").Split(','))
    .AllowAnyHeader()
    .AllowAnyMethod()));
builder.Services.AddAppAuth(builder.Environment);

var app = builder.Build();

if (args.Contains("migrate"))
{
    using var scope = app.Services.CreateScope();
    await Database.MigrateAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    return;
}

if (args is ["create-user", var email])
{
    Environment.ExitCode = await UserCli.CreateUserAsync(app.Services, email, Console.In, Console.Out);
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
if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.MapGet("/api/health", () => new HealthDto("ok")).WithName("Health");
app.MapAuthEndpoints();
app.MapFormTypeEndpoints();
app.MapFormEndpoints();
app.MapFormEventEndpoints();
app.MapBatteryTypeEndpoints();
app.MapBatteryEndpoints();

app.Run();

public partial class Program;
