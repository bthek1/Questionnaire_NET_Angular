using System.Security.Claims;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// The owner of a row is a tenant: every user of the tenant has the same rights.
// Every owner query goes through OwnedBy. Another tenant's row looks exactly like a
// missing one (404), so ids do not leak. Not a global query filter: the share-token
// endpoints serve respondents, who have no user.
//
// The public endpoints work on the tenant in the URL (CurrentTenant):
// - PublicIn: what its public page lists and offers to create from. The same for everyone,
//   its own users included.
// - ReachableIn: forms and batteries to open with a share token. Public ones, and private
//   ones for the users of that tenant.
// A battery type or battery is public when all its form types are.
public static class Ownership
{
    public static IQueryable<FormType> OwnedBy(this IQueryable<FormType> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.TenantId == id);
    }

    // What someone creates from a public type belongs to the tenant of the type.
    public static IQueryable<FormType> PublicIn(this IQueryable<FormType> q, Guid tenantId) =>
        q.Where(x => x.TenantId == tenantId && x.IsPublic);

    public static IQueryable<BatteryType> PublicIn(this IQueryable<BatteryType> q, Guid tenantId, TenantDbContext db) =>
        q.Where(x => x.TenantId == tenantId && !db.FormTypes.Any(t => !t.IsPublic && x.FormTypeIds.Contains(t.Id)));

    public static IQueryable<BatteryType> OwnedBy(this IQueryable<BatteryType> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.TenantId == id);
    }

    public static IQueryable<Form> PublicIn(this IQueryable<Form> q, Guid tenantId) =>
        q.Where(x => x.FormType.TenantId == tenantId && x.FormType.IsPublic);

    // Every endpoint that takes the share token of a form starts here.
    public static IQueryable<Form> ReachableIn(this IQueryable<Form> q, Guid tenantId, ClaimsPrincipal user) =>
        user.IsIn(tenantId) ? q.Where(x => x.FormType.TenantId == tenantId) : q.PublicIn(tenantId);

    public static IQueryable<Form> OwnedBy(this IQueryable<Form> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.FormType.TenantId == id);
    }

    public static IQueryable<Battery> PublicIn(this IQueryable<Battery> q, Guid tenantId) =>
        q.Where(x => x.BatteryType.TenantId == tenantId && x.Forms.All(f => f.FormType.IsPublic));

    public static IQueryable<Battery> ReachableIn(this IQueryable<Battery> q, Guid tenantId, ClaimsPrincipal user) =>
        user.IsIn(tenantId) ? q.Where(x => x.BatteryType.TenantId == tenantId) : q.PublicIn(tenantId);

    public static IQueryable<Battery> OwnedBy(this IQueryable<Battery> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.BatteryType.TenantId == id);
    }
}
