using System.Security.Claims;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

// The owner of a row is a tenant: every user of the tenant has the same rights.
// Every owner query goes through OwnedBy. Another tenant's row looks exactly like a
// missing one (404), so ids do not leak. Not a global query filter: the share-token
// endpoints serve respondents, who have no user.
public static class Ownership
{
    // AuthSetup refuses a session without this claim, so a signed-in user always has one.
    public static Guid TenantId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(TenantClaims.TenantId)!);

    public static bool IsVisitor(this ClaimsPrincipal user) => user.Identity?.IsAuthenticated is not true;

    public static IQueryable<FormType> OwnedBy(this IQueryable<FormType> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.TenantId == id);
    }

    public static bool IsOwnedBy(this FormType type, ClaimsPrincipal user) =>
        !user.IsVisitor() && type.TenantId == user.TenantId();

    // Types the caller may create a form or battery from: their own, or for a visitor any
    // tenant's. What a visitor creates belongs to the tenant of the type.
    public static IQueryable<FormType> UsableBy(this IQueryable<FormType> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.Where(x => x.TenantId != null) : q.OwnedBy(user);

    public static IQueryable<BatteryType> UsableBy(this IQueryable<BatteryType> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.Where(x => x.TenantId != null) : q.OwnedBy(user);

    public static IQueryable<BatteryType> OwnedBy(this IQueryable<BatteryType> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.TenantId == id);
    }

    // Rows the caller may list: their own, or for a visitor every tenant's. Rows without a
    // tenant stay hidden until create-user claims them.
    public static IQueryable<Form> VisibleTo(this IQueryable<Form> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.Where(x => x.FormType.TenantId != null) : q.OwnedBy(user);

    public static IQueryable<Form> OwnedBy(this IQueryable<Form> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.FormType.TenantId == id);
    }

    public static IQueryable<Battery> VisibleTo(this IQueryable<Battery> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.Where(x => x.BatteryType.TenantId != null) : q.OwnedBy(user);

    public static IQueryable<Battery> OwnedBy(this IQueryable<Battery> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.BatteryType.TenantId == id);
    }
}
