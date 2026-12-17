using System.Security.Claims;

namespace FormBuilder.Common;

// What the session says about its user. The auth side writes these claims, and the form side
// decides with them which rows the user may open (Ownership).
public static class AppClaims
{
    public const string Tenant = "tenant_id";
    public const string Permission = "permission";

    // May read the state of RabbitMQ. It belongs to no tenant, so it needs its own permission.
    public const string ReadBroker = "broker.read";

    // AuthSetup refuses a session without this claim, so a signed-in user always has one.
    public static Guid TenantId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirst(Tenant)!.Value);

    public static bool IsVisitor(this ClaimsPrincipal user) => user.Identity?.IsAuthenticated is not true;

    public static bool IsIn(this ClaimsPrincipal user, Guid tenantId) => !user.IsVisitor() && user.TenantId() == tenantId;

    public static bool May(this ClaimsPrincipal user, string permission) => user.HasClaim(Permission, permission);
}
