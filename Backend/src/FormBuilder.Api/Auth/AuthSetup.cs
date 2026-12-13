using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using FormBuilder.Api.Api;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Auth;

// Settings (configuration keys):
//   Auth:AllowRegistration    true lets anyone call /api/auth/register. Off unless set.
//   Auth:RateLimitPerMinute   requests per IP per minute to login, register and forgotPassword. Default 10.
//   Auth:VisitorWritesPerMinute   forms and batteries one IP may create per minute without an account. Default 10.
// All are read per request, so a test host can change them with UseSetting.
public static class AuthSetup
{
    public const string AllowRegistration = "Auth:AllowRegistration";
    public const string RateLimitPerMinute = "Auth:RateLimitPerMinute";

    public const string VisitorWritesPerMinute = "Auth:VisitorWritesPerMinute";
    public const string VisitorWritePolicy = "visitor-write";

    public const string EveryTenantPolicy = "every-tenant";

    private static readonly string[] LimitedPaths =
        ["/api/auth/login", "/api/auth/register", "/api/auth/forgotPassword"];

    public static void AddAppAuth(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        // Secure by default: every endpoint needs a signed-in user unless it says
        // AllowAnonymous. A new endpoint cannot be public by accident.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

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
            .AddClaimsPrincipalFactory<TenantClaims>()
            .AddEntityFrameworkStores<CatalogDbContext>();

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

            // A session from before tenants has no tenant claim: end it, so the user signs in
            // again. Identity's own check of the security stamp runs first.
            var validate = o.Events.OnValidatePrincipal;
            o.Events.OnValidatePrincipal = async ctx =>
            {
                await validate(ctx);
                if (ctx.Principal?.HasClaim(c => c.Type == TenantClaims.TenantId) is false) ctx.RejectPrincipal();
            };
        });

        services.AddDataProtection()
            .SetApplicationName("FormBuilder")
            .PersistKeysToDbContext<CatalogDbContext>();

        if (string.IsNullOrEmpty(config["SMTP_URL"]))
        {
            services.AddTransient<IEmailSender<AppUser>, LoggingEmailSender>();
            services.AddTransient<IOwnerMailer, LoggingEmailSender>();
        }
        else
        {
            services.AddTransient<IEmailSender<AppUser>, SmtpEmailSender>();
            services.AddTransient<IOwnerMailer, SmtpEmailSender>();
        }
        services.AddSingleton<DevMailbox>();

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                IsLimited(ctx.Request.Path)
                    ? PerAddress(ctx, RateLimitPerMinute)
                    : RateLimitPartition.GetNoLimiter(""));
            // Anonymous callers write rows. A separate count, so a visitor who creates many
            // forms can still sign in. Signed-in users are not limited.
            o.AddPolicy(VisitorWritePolicy, ctx =>
                ctx.User.IsVisitor() ? PerAddress(ctx, VisitorWritesPerMinute) : RateLimitPartition.GetNoLimiter(""));
            // Anyone can call these, and each run connects to every tenant's database in turn. So this
            // is also the number of connections they use on the server.
            o.AddPolicy(EveryTenantPolicy, _ => RateLimitPartition.GetConcurrencyLimiter("", _ =>
                new ConcurrencyLimiterOptions { PermitLimit = 4, QueueLimit = 50 }));
            o.OnRejected = (ctx, _) => ctx.HttpContext.RequestServices
                .GetRequiredService<IProblemDetailsService>()
                .WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = ctx.HttpContext,
                    ProblemDetails = { Status = StatusCodes.Status429TooManyRequests, Detail = "Too many attempts. Try again in a minute." },
                });
        });
    }

    private static RateLimitPartition<string> PerAddress(HttpContext ctx, string setting) =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue(setting, 10),
                Window = TimeSpan.FromMinutes(1),
            });

    private static bool IsLimited(PathString path) =>
        LimitedPaths.Any(p => path.Equals(p, StringComparison.OrdinalIgnoreCase));
}
