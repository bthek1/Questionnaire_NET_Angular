using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Auth;

// Settings (configuration keys):
//   Auth:AllowRegistration    true lets anyone call /api/auth/register. Off unless set.
//   Auth:RateLimitPerMinute   requests per IP per minute to login, register and forgotPassword. Default 10.
// Both are read per request, so a test host can change them with UseSetting.
public static class AuthSetup
{
    public const string AllowRegistration = "Auth:AllowRegistration";
    public const string RateLimitPerMinute = "Auth:RateLimitPerMinute";

    private static readonly string[] LimitedPaths =
        ["/api/auth/login", "/api/auth/register", "/api/auth/forgotPassword"];

    public static void AddAppAuth(this IServiceCollection services, IHostEnvironment env)
    {
        services.AddAuthorization();

        // Password rules follow NIST SP 800-63B: length matters, composition rules do not.
        services.AddIdentityApiEndpoints<AppUser>(o =>
            {
                o.Password.RequiredLength = 12;
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequiredUniqueChars = 1;
                o.User.RequireUniqueEmail = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddEntityFrameworkStores<AppDbContext>();

        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            // Development serves the API and the dev proxy over plain http://localhost.
            o.Cookie.SecurePolicy = env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.ExpireTimeSpan = TimeSpan.FromDays(14);
            // No login redirect to turn off: the default scheme from AddIdentityApiEndpoints
            // sends challenges to the bearer handler, which answers 401 and 403.
            o.SlidingExpiration = true;
        });

        services.AddDataProtection()
            .SetApplicationName("FormBuilder")
            .PersistKeysToDbContext<AppDbContext>();

        services.AddTransient<IEmailSender<AppUser>, LoggingEmailSender>();

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                IsLimited(ctx.Request.Path)
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = ctx.RequestServices.GetRequiredService<IConfiguration>()
                                .GetValue(RateLimitPerMinute, 10),
                            Window = TimeSpan.FromMinutes(1),
                        })
                    : RateLimitPartition.GetNoLimiter(""));
            o.OnRejected = (ctx, _) => ctx.HttpContext.RequestServices
                .GetRequiredService<IProblemDetailsService>()
                .WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = ctx.HttpContext,
                    ProblemDetails = { Status = StatusCodes.Status429TooManyRequests, Detail = "Too many attempts. Try again in a minute." },
                });
        });
    }

    private static bool IsLimited(PathString path) =>
        LimitedPaths.Any(p => path.Equals(p, StringComparison.OrdinalIgnoreCase));
}
