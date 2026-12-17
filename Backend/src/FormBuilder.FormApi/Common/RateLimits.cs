using System.Threading.RateLimiting;

namespace FormBuilder.Common;

public static class RateLimits
{
    // `setting` holds the requests per IP per minute. Read per request, so a test host can change it.
    public static RateLimitPartition<string> PerAddress(HttpContext ctx, string setting) =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue(setting, 10),
                Window = TimeSpan.FromMinutes(1),
            });

    public static void AddRateLimitProblem(this IServiceCollection services) => services.AddRateLimiter(o =>
    {
        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        o.OnRejected = (ctx, _) => ctx.HttpContext.RequestServices
            .GetRequiredService<IProblemDetailsService>()
            .WriteAsync(new ProblemDetailsContext
            {
                HttpContext = ctx.HttpContext,
                ProblemDetails = { Status = StatusCodes.Status429TooManyRequests, Detail = "Too many attempts. Try again in a minute." },
            });
    });
}
