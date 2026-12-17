namespace FormBuilder.Common;

public record HealthDto(string Status);

// What both APIs set up the same way. Each still calls AddValidation itself: its source generator
// reads the endpoints of the project that calls it.
public static class ApiDefaults
{
    public static void AddApiDefaults(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddProblemDetails(o => o.CustomizeProblemDetails = ApiJson.CamelCaseErrorKeys);
        services.ConfigureHttpJsonOptions(o => ApiJson.Configure(o.SerializerOptions));
        services.AddCors(o => o.AddDefaultPolicy(p => p
            .WithOrigins((config["CORS_ALLOWED_ORIGINS"] ?? "http://localhost:4200").Split(','))
            .AllowAnyHeader()
            .AllowAnyMethod()));
        services.AddRateLimitProblem();
    }

    public static void UseApiDefaults(this WebApplication app)
    {
        // Development throws BadHttpRequestException for an unreadable body; keep its 400.
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            StatusCodeSelector = e => e is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError,
        });
        app.UseStatusCodePages();
        app.UseCors();
    }

    // Answers without a session, so a load balancer or `docker compose` can ask it.
    public static void MapHealth(this WebApplication app, string path, string name) =>
        app.MapGet(path, () => new HealthDto("ok")).WithName(name).AllowAnonymous();
}
