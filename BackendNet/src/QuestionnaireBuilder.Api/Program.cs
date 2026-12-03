using Microsoft.EntityFrameworkCore;
using QuestionnaireBuilder.Api.Api;
using QuestionnaireBuilder.Api.Data;
using QuestionnaireBuilder.Api.Json;
using QuestionnaireBuilder.Api.Pdf;

ResponsePdf.Configure();

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseNpgsql(Database.ConnectionString(sp.GetRequiredService<IConfiguration>())));
builder.Services.ConfigureHttpJsonOptions(o => ApiJson.Configure(o.SerializerOptions));
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins((builder.Configuration["CORS_ALLOWED_ORIGINS"] ?? "http://localhost:5173").Split(','))
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

if (args.Contains("migrate"))
{
    using var scope = app.Services.CreateScope();
    await Database.MigrateAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    return;
}

app.UseCors();
app.MapGet("/api/health", () => new { status = "ok" });
app.MapQuestionnaireTypeEndpoints();
app.MapQuestionnaireEndpoints();
app.MapBatteryTypeEndpoints();
app.MapBatteryEndpoints();

app.Run();

public partial class Program;
