using System.Security.Claims;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.EntityFrameworkCore;

namespace EndpointStyles.Shared;

// The one rule every sample needs that the API keeps private (BatteryEndpoints.MissingFormTypes).
// A domain rule, not endpoint code, so every style may share it.
public static class BatteryTypeRules
{
    public const string NotFound = "Battery type";

    // A battery type may list only the caller's own form types. Another tenant's type reads as missing.
    public static async Task<string[]> MissingFormTypes(List<Guid>? ids, ClaimsPrincipal user, TenantDbContext db, CancellationToken ct = default)
    {
        if (ids is null) return [];
        var distinct = ids.Distinct().ToList();
        var existing = await db.FormTypes.OwnedBy(user).Where(x => distinct.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
        return [.. distinct.Except(existing).Select(missing => $"Form type \"{missing}\" does not exist.")];
    }

    // PATCH semantics of the API: null or missing means unchanged.
    public static void Apply(BatteryType type, string? title, string? description, List<Guid>? formTypeIds)
    {
        if (title is not null) type.Title = title.Trim();
        if (description is not null) type.Description = RequestText.BlankToNull(description);
        if (formTypeIds is not null) type.FormTypeIds = formTypeIds;
    }
}
