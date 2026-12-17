using System.Threading.RateLimiting;

namespace FormBuilder.FormApi.Api;

// Limits for callers without an account.
// Settings (configuration keys):
//   Auth:VisitorWritesPerMinute   forms and batteries one IP may create per minute. Default 10.
public static class VisitorLimits
{
    public const string WritesPerMinute = "Auth:VisitorWritesPerMinute";
    public const string WritePolicy = "visitor-write";
    public const string EveryTenantPolicy = "every-tenant";

    public static void AddVisitorLimits(this IServiceCollection services) => services.AddRateLimiter(o =>
    {
        // Anonymous callers write rows. A separate count, so a visitor who creates many
        // forms can still sign in. Signed-in users are not limited.
        o.AddPolicy(WritePolicy, ctx =>
            ctx.User.IsVisitor() ? RateLimits.PerAddress(ctx, WritesPerMinute) : RateLimitPartition.GetNoLimiter(""));
        // Anyone can call these, and each run connects to every tenant's database in turn. So this
        // is also the number of connections they use on the server.
        o.AddPolicy(EveryTenantPolicy, _ => RateLimitPartition.GetConcurrencyLimiter("", _ =>
            new ConcurrencyLimiterOptions { PermitLimit = 4, QueueLimit = 50 }));
    });
}
