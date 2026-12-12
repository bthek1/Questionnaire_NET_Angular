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

    public static bool IsVisitor(this ClaimsPrincipal user) => user.Identity?.IsAuthenticated is not true;

    public static IQueryable<FormType> OwnedBy(this IQueryable<FormType> q, ClaimsPrincipal user)
    {
        var id = user.UserId();
        return q.Where(x => x.OwnerId == id);
    }

    public static bool IsOwnedBy(this FormType type, ClaimsPrincipal user) =>
        !user.IsVisitor() && type.OwnerId == user.UserId();

    // Types the caller may create a form or battery from: their own, or for a visitor any
    // owner's. What a visitor creates belongs to the owner of the type.
    public static IQueryable<FormType> UsableBy(this IQueryable<FormType> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.Where(x => x.OwnerId != null) : q.OwnedBy(user);

    public static IQueryable<BatteryType> UsableBy(this IQueryable<BatteryType> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.Where(x => x.OwnerId != null) : q.OwnedBy(user);

    public static IQueryable<BatteryType> OwnedBy(this IQueryable<BatteryType> q, ClaimsPrincipal user)
    {
        var id = user.UserId();
        return q.Where(x => x.OwnerId == id);
    }

    // Rows the caller may list: their own, or for a visitor every owner's. Rows without an
    // owner stay hidden until create-user claims them.
    public static IQueryable<Form> VisibleTo(this IQueryable<Form> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.Where(x => x.FormType.OwnerId != null) : q.OwnedBy(user);

    public static IQueryable<Form> OwnedBy(this IQueryable<Form> q, ClaimsPrincipal user)
    {
        var id = user.UserId();
        return q.Where(x => x.FormType.OwnerId == id);
    }

    public static IQueryable<Battery> VisibleTo(this IQueryable<Battery> q, ClaimsPrincipal user) =>
        user.IsVisitor() ? q.Where(x => x.BatteryType.OwnerId != null) : q.OwnedBy(user);

    public static IQueryable<Battery> OwnedBy(this IQueryable<Battery> q, ClaimsPrincipal user)
    {
        var id = user.UserId();
        return q.Where(x => x.BatteryType.OwnerId == id);
    }
}
