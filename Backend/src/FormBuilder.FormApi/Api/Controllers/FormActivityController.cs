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
    private const int LargePayload = 8 * 1024;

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
        var events = (await Shortened(db)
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

    // The page shows 40 characters of an answer. A photo stays in the database: of a large
    // payload only the file names come out, or a note when it holds none.
    private static IQueryable<CommandLogEntry> Shortened(TenantDbContext db) => db.CommandLog.FromSql($"""
        SELECT id, tenant_id, at, user_id, visitor_id, seq, client_at, command, entity, entity_id, action, label, changes_json,
               CASE WHEN pg_column_size(payload_json) <= {LargePayload} THEN payload_json
                    ELSE payload_json - 'data' - 'value' || jsonb_build_object('value', coalesce(
                        nullif(jsonb_path_query_array(payload_json, '$.value[*] ? (@.content.type() == "string").name'), '[]'),
                        '"(large answer)"'))
               END AS payload_json
        FROM command_log WHERE seq IS NOT NULL
        """).AsNoTracking();
}
