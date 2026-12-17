using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;

namespace FormBuilder.FormApi.Api;

// The respondent's interaction log. See Frontend/src/app/lib/form-events.ts for the
// event types and how they fold into answers.
public static class FormEventEndpoints
{
    private const string Model = "Form";

    public static void MapFormEventEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/forms").WithTags("Form events");
        var open = app.MapTenantGroup("/forms").WithTags("Form events");

        // `after` returns only later events: an open form loads what other people changed
        // with it, after a signal from the stream (FormStreamEndpoints).
        // After the submit the answers are the owner's. Anyone else gets only the `completed`
        // event, which holds none, so a page that is still open learns that the form is closed.
        open.MapGet("by-token/{token:guid}/events", async Task<Results<Ok<List<FormEventDto>>, ProblemHttpResult>> (Guid token, int? after, CurrentTenant tenant, ClaimsPrincipal user, TenantDbContext db, VisitorIdentity visitor) =>
        {
            var form = await db.Forms.ReachableIn(tenant.Id, user).Where(x => x.ShareToken == token)
                .Select(x => new { x.Id, x.SubmittedAt }).FirstOrDefaultAsync();
            if (form is null) return ApiResults.NotFound(Model);

            var events = await List(db, form.Id, after ?? -1);
            if (form.SubmittedAt is not null && !user.IsIn(tenant.Id))
                events.RemoveAll(e => e.Type != "completed");
            return TypedResults.Ok(events.ConvertAll(e => FormEventDto.ForRespondent(e, visitor.Current)));
        })
            .WithName("ListFormEventsByToken")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapGet("{id:guid}/events", async Task<Results<Ok<List<FormEventDto>>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db, VisitorIdentity visitor) =>
            await db.Forms.OwnedBy(user).AnyAsync(x => x.Id == id)
                ? TypedResults.Ok((await List(db, id)).ConvertAll(e => FormEventDto.ForOwner(e, user.TenantId(), visitor.Current)))
                : ApiResults.NotFound(Model))
            .WithName("ListFormEvents")
            .ProducesProblem(StatusCodes.Status404NotFound);

        open.MapPost("by-token/{token:guid}/events", async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> (Guid token, AppendFormEventsRequest req, CurrentTenant tenant, ClaimsPrincipal user, TenantDbContext db, TimeProvider time, VisitorIdentity visitor, IFormSignals signals) =>
        {
            var events = req.Events!;

            // Several people may write to one form. The row lock makes the checks and the insert
            // one step, and a submit waits for it (it updates the same row).
            await using var transaction = await db.Database.BeginTransactionAsync();
            var form = await db.Forms.FromSql($"SELECT * FROM forms WHERE share_token = {token} FOR UPDATE")
                .ReachableIn(tenant.Id, user)
                .Select(x => new { x.Id, x.SubmittedAt }).FirstOrDefaultAsync();
            if (form is null) return ApiResults.NotFound(Model);
            if (form.SubmittedAt is not null) return ApiResults.Conflict("This form was already submitted.");
            if (Invalid(events) is { } invalid) return invalid;

            var seqs = events.Select(e => e.Seq!.Value).ToArray();
            var stored = await db.RespondentEvents.CountAsync(x => x.FormId == form.Id);
            var taken = await db.RespondentEvents.AsNoTracking()
                .Where(x => x.FormId == form.Id && seqs.Contains(x.Seq!.Value)).ToDictionaryAsync(x => x.Seq!.Value);
            // A taken seq is a resend when it holds the same event. Otherwise someone else wrote it
            // first, and the browser must renumber: skipping the event would lose an answer.
            if (events.Any(e => taken.TryGetValue(e.Seq!.Value, out var x) && !IsResend(x, e)))
                return ApiResults.Conflict("Someone else changed this form. Load the new events and send yours again.");
            if (stored + seqs.Length - taken.Count > FormEventLimits.PerForm)
                return ApiResults.BadRequest($"A form stores at most {FormEventLimits.PerForm} events.");

            var types = events.Select(e => e.Type!).ToArray();
            var payloads = events.Select(e => e.Payload.GetRawText()).ToArray();
            var ats = events.Select(e => e.At!.Value.UtcDateTime).ToArray();
            var now = time.GetUtcNowMicros();
            var visitorId = visitor.GetOrCreate();

            // A retried batch skips the seqs already stored, and the first stored event marks
            // the form as started.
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
            await transaction.CommitAsync();
            if (seqs.Length > taken.Count) signals.Publish(new FormSignal(tenant.Id, form.Id, seqs.Max()));
            return TypedResults.NoContent();
        })
            .WithName("AppendFormEvents")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    // Not the visitor: a resend may come from a browser whose first cookie was never stored.
    // Postgres keeps microseconds, so the stored time can be slightly earlier.
    private static bool IsResend(FormEvent stored, FormEventInput sent) =>
        stored.Type == sent.Type
        && (stored.ClientAt - sent.At!.Value.UtcDateTime).Duration() < TimeSpan.FromMilliseconds(1)
        && JsonNode.DeepEquals(JsonNode.Parse(stored.PayloadJson), JsonNode.Parse(sent.Payload.GetRawText()));

    private static Task<List<FormEvent>> List(TenantDbContext db, Guid formId, int after = -1) =>
        db.RespondentEvents.AsNoTracking().Where(x => x.FormId == formId && x.Seq > after).OrderBy(x => x.Seq).ToListAsync();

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
