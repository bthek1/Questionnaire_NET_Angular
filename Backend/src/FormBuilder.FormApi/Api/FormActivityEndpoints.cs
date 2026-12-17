using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// The owner's recent respondent activity, grouped by form. Ordered by server time:
// client clocks can be wrong, and a late batch should still move its form to the top.
public static class FormActivityEndpoints
{
    public const int EventsPerForm = 10;

    public static void MapFormActivityEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/forms/activity", async Task<Ok<List<FormActivityDto>>> (
                ClaimsPrincipal user, TenantDbContext db, VisitorIdentity visitor, [Range(1, 100)] int limit = 20) =>
            {
                var owned = db.Forms.OwnedBy(user);
                var latest = await db.RespondentEvents
                    .Where(e => owned.Any(f => f.Id == e.FormId))
                    .GroupBy(e => e.FormId)
                    .Select(g => new { FormId = g.Key, LastAt = g.Max(e => e.ServerAt), Count = g.Count() })
                    .OrderByDescending(x => x.LastAt)
                    .Take(limit)
                    .ToListAsync();
                var ids = latest.Select(x => x.FormId).ToList();

                var forms = await owned.Where(f => ids.Contains(f.Id))
                    .Select(f => new { f.Id, f.Name, f.FormTypeId, f.FormType.Title, f.StartedAt, f.SubmittedAt })
                    .ToDictionaryAsync(f => f.Id);
                // EF cannot translate a Take inside a GroupBy; the (form_id, seq) index serves this count.
                var events = (await db.RespondentEvents
                        .Where(e => ids.Contains(e.FormId)
                            && db.RespondentEvents.Count(o => o.FormId == e.FormId && o.Seq > e.Seq) < EventsPerForm)
                        .ToListAsync())
                    .ToLookup(e => e.FormId);

                return TypedResults.Ok(latest.Select(x =>
                {
                    var f = forms[x.FormId];
                    return new FormActivityDto(f.Id, f.Name, f.FormTypeId, f.Title, f.StartedAt, f.SubmittedAt,
                        x.LastAt, x.Count,
                        [.. events[x.FormId].OrderByDescending(e => e.Seq).Select(e => FormEventDto.ForOwner(e, user.TenantId(), visitor.Current))]);
                }).ToList());
            })
            .WithTags("Form events")
            .WithName("ListFormActivity")
            .ProducesValidationProblem();
    }
}
