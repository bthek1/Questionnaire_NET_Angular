using FormBuilder.FormApi.Data;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Commands;

public static class FormTypeChecks
{
    // The stored list can name a form type that was deleted later. Check before inserting,
    // instead of failing on the foreign key mid-insert. A type outside `allowed` (another
    // owner's) reads as missing.
    public static async Task<string[]> Missing(List<Guid> ids, IQueryable<FormType> allowed, CancellationToken ct = default)
    {
        var distinct = ids.Distinct().ToList();
        var existing = await allowed.Where(x => distinct.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
        return [.. distinct.Except(existing).Select(missing => $"Form type \"{missing}\" does not exist.")];
    }
}
