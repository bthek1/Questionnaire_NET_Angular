using System.Security.Claims;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

// Every owner query goes through OwnedBy. Another owner's row looks exactly like a
// missing one (404), so ids do not leak. Not a global query filter: the share-token
// endpoints serve respondents, who have no user.
public static class Ownership
{
    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static IQueryable<FormType> OwnedBy(this IQueryable<FormType> q, ClaimsPrincipal user)
    {
        var id = user.UserId();
        return q.Where(x => x.OwnerId == id);
    }

    public static IQueryable<BatteryType> OwnedBy(this IQueryable<BatteryType> q, ClaimsPrincipal user)
    {
        var id = user.UserId();
        return q.Where(x => x.OwnerId == id);
    }

    public static IQueryable<Form> OwnedBy(this IQueryable<Form> q, ClaimsPrincipal user)
    {
        var id = user.UserId();
        return q.Where(x => x.FormType.OwnerId == id);
    }

    public static IQueryable<Battery> OwnedBy(this IQueryable<Battery> q, ClaimsPrincipal user)
    {
        var id = user.UserId();
        return q.Where(x => x.BatteryType.OwnerId == id);
    }
}
