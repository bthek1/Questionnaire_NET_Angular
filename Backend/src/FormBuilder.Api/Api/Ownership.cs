using System.Security.Claims;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

// The owner of a row is a tenant: every user of the tenant has the same rights.
// Every owner query goes through OwnedBy. Another tenant's row looks exactly like a
// missing one (404), so ids do not leak. Not a global query filter: the share-token
// endpoints serve respondents, who have no user.
//
// Everyone else reaches only what a public form type allows, with or without an account:
// - UsableBy: types to create from. Own types, and the public types of every tenant.
// - ReachableBy: forms and batteries to open with a share token. The same rule.
// - VisibleTo: rows in a list. Own rows, or for a visitor the public rows of every tenant.
// A battery type or battery is public when all its form types are.
public static class Ownership
{
    // AuthSetup refuses a session without this claim, so a signed-in user always has one.
    public static Guid TenantId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(TenantClaims.TenantId)!);

    public static bool IsVisitor(this ClaimsPrincipal user) => user.Identity?.IsAuthenticated is not true;

    // The tenant of the caller, or an id that no tenant has.
    private static Guid TenantOrNone(this ClaimsPrincipal user) => user.IsVisitor() ? Guid.Empty : user.TenantId();

    public static IQueryable<FormType> OwnedBy(this IQueryable<FormType> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.TenantId == id);
    }

    public static bool IsOwnedBy(this FormType type, ClaimsPrincipal user) =>
        !user.IsVisitor() && type.TenantId == user.TenantId();

    public static bool IsOwnedBy(this BatteryType type, ClaimsPrincipal user) =>
        !user.IsVisitor() && type.TenantId == user.TenantId();

    // What someone creates from another tenant's type belongs to the tenant of the type.
    // Types without a tenant stay hidden until create-user claims them.
    public static IQueryable<FormType> UsableBy(this IQueryable<FormType> q, ClaimsPrincipal user)
    {
        var id = user.TenantOrNone();
        return q.Where(x => x.TenantId != null && (x.IsPublic || x.TenantId == id));
    }

    public static IQueryable<FormType> VisibleTo(this IQueryable<FormType> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.UsableBy(user) : q.OwnedBy(user);

    public static IQueryable<BatteryType> UsableBy(this IQueryable<BatteryType> q, ClaimsPrincipal user, TenantDbContext db)
    {
        var id = user.TenantOrNone();
        return q.Where(x => x.TenantId != null
            && (x.TenantId == id || !db.FormTypes.Any(t => !t.IsPublic && x.FormTypeIds.Contains(t.Id))));
    }

    public static IQueryable<BatteryType> OwnedBy(this IQueryable<BatteryType> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.TenantId == id);
    }

    public static IQueryable<Form> VisibleTo(this IQueryable<Form> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.Where(x => x.FormType.TenantId != null && x.FormType.IsPublic) : q.OwnedBy(user);

    // Every endpoint that takes the share token of a form starts here.
    public static IQueryable<Form> ReachableBy(this IQueryable<Form> q, ClaimsPrincipal user)
    {
        var id = user.TenantOrNone();
        return q.Where(x => x.FormType.IsPublic || x.FormType.TenantId == id);
    }

    public static IQueryable<Form> OwnedBy(this IQueryable<Form> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.FormType.TenantId == id);
    }

    public static IQueryable<Battery> VisibleTo(this IQueryable<Battery> q, ClaimsPrincipal user) =>
        user.IsVisitor()
            ? q.Where(x => x.BatteryType.TenantId != null && x.Forms.All(f => f.FormType.IsPublic))
            : q.OwnedBy(user);

    public static IQueryable<Battery> ReachableBy(this IQueryable<Battery> q, ClaimsPrincipal user)
    {
        var id = user.TenantOrNone();
        return q.Where(x => x.BatteryType.TenantId == id || x.Forms.All(f => f.FormType.IsPublic));
    }

    public static IQueryable<Battery> OwnedBy(this IQueryable<Battery> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.BatteryType.TenantId == id);
    }
}
