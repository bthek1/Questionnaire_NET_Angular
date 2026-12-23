using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// The owner's recent respondent activity, grouped by form. Ordered by server time:
// client clocks can be wrong, and a late batch should still move its form to the top.
[ApiController]
[Route("api/forms/activity")]
[Tags("Respondent commands")]
public sealed class FormActivityController : ControllerBase
{
    public const int CommandsPerForm = 10;

    [HttpGet]
    [EndpointName("ListFormActivity")]
    [ProducesValidationProblem]
    public async Task<Ok<List<FormActivityDto>>> List(TenantDbContext db, VisitorIdentity visitor, [Range(1, 100)] int limit = 20)
    {
        var owned = db.Forms.OwnedBy(User);
        var latest = await db.RespondentLog
            .Where(e => owned.Any(f => f.Id == e.EntityId))
            .GroupBy(e => e.EntityId)
            .Select(g => new { FormId = g.Key, LastAt = g.Max(e => e.At), Count = g.Count() })
            .OrderByDescending(x => x.LastAt)
            .Take(limit)
            .ToListAsync();
        var ids = latest.Select(x => x.FormId).ToList();

        var forms = await owned.Where(f => ids.Contains(f.Id))
            .Select(f => new { f.Id, f.Name, f.FormTypeId, f.FormType.Title, f.StartedAt, f.SubmittedAt })
            .ToDictionaryAsync(f => f.Id);
        // EF cannot translate a Take inside a GroupBy; the (entity_id, seq) index serves this count.
        var events = (await db.RespondentLog
                .Where(e => ids.Contains(e.EntityId)
                    && db.RespondentLog.Count(o => o.EntityId == e.EntityId && o.Seq > e.Seq) < CommandsPerForm)
                .ToListAsync())
            .ToLookup(e => e.EntityId);

        return TypedResults.Ok(latest.Select(x =>
        {
            var f = forms[x.FormId];
            return new FormActivityDto(f.Id, f.Name, f.FormTypeId, f.Title, f.StartedAt, f.SubmittedAt,
                x.LastAt, x.Count,
                [.. events[x.FormId].OrderByDescending(e => e.Seq).Select(e => RespondentCommandDto.ForOwner(e, User.TenantId(), visitor.Current))]);
        }).ToList());
    }
}
