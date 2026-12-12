using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

// The respondent's interaction log. See Frontend/src/app/lib/form-events.ts for the
// event types and how they fold into answers.
public static class FormEventEndpoints
{
    private const string Model = "Form";

    public static void MapFormEventEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/forms").WithTags("Form events");

        g.MapGet("by-token/{token:guid}/events", async Task<Results<Ok<List<FormEventDto>>, ProblemHttpResult>> (Guid token, AppDbContext db) =>
            await db.Forms.Where(x => x.ShareToken == token).Select(x => (Guid?)x.Id).FirstOrDefaultAsync() is { } id
                ? TypedResults.Ok((await List(db, id)).ConvertAll(FormEventDto.ForRespondent))
                : ApiResults.NotFound(Model))
            .WithName("ListFormEventsByToken")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapGet("{id:guid}/events", async Task<Results<Ok<List<FormEventDto>>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, AppDbContext db) =>
            await db.Forms.OwnedBy(user).AnyAsync(x => x.Id == id)
                ? TypedResults.Ok((await List(db, id)).ConvertAll(e => FormEventDto.ForOwner(e, user.UserId())))
                : ApiResults.NotFound(Model))
            .WithName("ListFormEvents")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPost("by-token/{token:guid}/events", async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> (Guid token, AppendFormEventsRequest req, AppDbContext db, TimeProvider time, VisitorIdentity visitor) =>
        {
            var form = await db.Forms.Where(x => x.ShareToken == token)
                .Select(x => new { x.Id, x.SubmittedAt }).FirstOrDefaultAsync();
            if (form is null) return ApiResults.NotFound(Model);
            if (form.SubmittedAt is not null) return ApiResults.Conflict("This form was already submitted.");

            var events = req.Events!;
            if (Invalid(events) is { } invalid) return invalid;

            var seqs = events.Select(e => e.Seq!.Value).ToArray();
            var stored = await db.RespondentEvents.CountAsync(x => x.FormId == form.Id);
            var resent = await db.RespondentEvents.CountAsync(x => x.FormId == form.Id && seqs.Contains(x.Seq!.Value));
            if (stored + seqs.Length - resent > FormEventLimits.PerForm)
                return ApiResults.BadRequest($"A form stores at most {FormEventLimits.PerForm} events.");

            var types = events.Select(e => e.Type!).ToArray();
            var payloads = events.Select(e => e.Payload.GetRawText()).ToArray();
            var ats = events.Select(e => e.At!.Value.UtcDateTime).ToArray();
            var now = time.GetUtcNowMicros();
            var visitorId = visitor.GetOrCreate();

            // One statement: a retried batch skips the seqs already stored, a submit that
            // lands after the check above still blocks the insert, and the first stored
            // event marks the form as started.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                WITH inserted AS (
                    INSERT INTO form_events (form_id, seq, type, payload_json, client_at, server_at, visitor_id)
                    SELECT f.id, u.seq, u.type, u.payload::jsonb, u.at, {now}, {visitorId}::uuid
                    FROM forms AS f, unnest({seqs}, {types}, {payloads}, {ats}) AS u(seq, type, payload, at)
                    WHERE f.id = {form.Id} AND f.submitted_at IS NULL
                    ON CONFLICT (form_id, seq) DO NOTHING
                    RETURNING 1)
                UPDATE forms SET started_at = {now}
                WHERE id = {form.Id} AND started_at IS NULL AND EXISTS (SELECT 1 FROM inserted)
                """);
            return TypedResults.NoContent();
        })
            .WithName("AppendFormEvents")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static Task<List<FormEvent>> List(AppDbContext db, Guid formId) =>
        db.RespondentEvents.AsNoTracking().Where(x => x.FormId == formId).OrderBy(x => x.Seq).ToListAsync();

    // Checks AddValidation() cannot express: they span the batch or read the JSON.
    private static ValidationProblem? Invalid(List<FormEventInput> events)
    {
        if (events.Select(e => e.Seq).Distinct().Count() != events.Count)
            return ApiResults.Invalid("events", "Each seq may appear only once in a batch.");
        for (var i = 0; i < events.Count; i++)
        {
            var payload = events[i].Payload;
            if (payload.ValueKind == JsonValueKind.Undefined)
                return ApiResults.Invalid($"events[{i}].payload", "The Payload field is required.");
            if (payload.ValueKind != JsonValueKind.Object)
                return ApiResults.Invalid($"events[{i}].payload", "The payload must be a JSON object.");
            if (Encoding.UTF8.GetByteCount(payload.GetRawText()) > FormEventLimits.PayloadBytes)
                return ApiResults.Invalid($"events[{i}].payload", "The payload may be at most 64 KB.");
        }
        return null;
    }
}
