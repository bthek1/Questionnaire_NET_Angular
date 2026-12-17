using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FormBuilder.FormApi.Auth;

// Settings (configuration keys):
//   Auth:AllowRegistration    true lets anyone call /api/auth/register. Off unless set.
//   Auth:RateLimitPerMinute   requests per IP per minute to login, register and forgotPassword. Default 10.
// All are read per request, so a test host can change them with UseSetting.
public static class AuthSetup
{
    public const string AllowRegistration = "Auth:AllowRegistration";
    public const string RateLimitPerMinute = "Auth:RateLimitPerMinute";

    private static readonly string[] LimitedPaths =
        ["/api/auth/login", "/api/auth/register", "/api/auth/forgotPassword"];

    public const string DatabaseName = "form_builder_auth";

    // ConnectionStrings:Auth, or else the DB_* settings with AUTH_DB_NAME. Only sign-in, the account
    // page and the email worker use it, so a small pool keeps connections for the tenant databases.
    public static string ConnectionString(IConfiguration config) =>
        new NpgsqlConnectionStringBuilder(Postgres.ConnectionString(config, "Auth", config["AUTH_DB_NAME"] ?? DatabaseName))
        {
            MaxPoolSize = 10,
        }.ConnectionString;

    public static async Task MigrateAsync(IServiceProvider services, TextWriter output, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        output.WriteLine($"auth: {await DbMigrations.ApplyAsync(scope.ServiceProvider.GetRequiredService<AuthDbContext>(), ct)}");
    }

    public static void AddAppAuth(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        services.AddDbContext<AuthDbContext>((sp, options) =>
            options.UseNpgsql(ConnectionString(sp.GetRequiredService<IConfiguration>())));
        services.AddScoped<SigningKeys>();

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
            .AddEntityFrameworkStores<AuthDbContext>();

        services.ConfigureApplicationCookie(o =>
        {
            // Only the auth side receives the session. The form side gets the access token (TokenEndpoints).
            o.Cookie.Name = "session";
            o.Cookie.Path = AccessToken.AuthPrefix;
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
                if (ctx.Principal?.HasClaim(c => c.Type == AppClaims.Tenant) is false) ctx.RejectPrincipal();
            };
        });

        // The time that a changed password, email or permission needs to reach the other sessions.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));

        services.AddDataProtection()
            .SetApplicationName("FormBuilder")
            .PersistKeysToDbContext<AuthDbContext>();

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
        if (config["RABBITMQ_URL"] is { Length: > 0 } broker) services.AddRabbitMqService<OwnerEmailWorker>(broker);

        services.AddRateLimiter(o =>
        {
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                IsLimited(ctx.Request.Path)
                    ? RateLimits.PerAddress(ctx, RateLimitPerMinute)
                    : RateLimitPartition.GetNoLimiter(""));
        });
    }

    private static bool IsLimited(PathString path) =>
        LimitedPaths.Any(p => path.Equals(p, StringComparison.OrdinalIgnoreCase));
}
