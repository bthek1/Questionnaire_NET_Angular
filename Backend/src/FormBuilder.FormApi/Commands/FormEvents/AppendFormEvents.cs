using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Commands.FormEvents;

/// <summary>
/// Appends a batch of the respondent's events. Idempotent on (form, seq): a resent batch skips
/// what is stored. See Frontend/forms/src/app/lib/form-events.ts for the event types.
/// </summary>
public sealed record AppendFormEvents(Guid Token, List<FormEventInput> Events, Guid TenantId, ClaimsPrincipal User) : ICommand<Unit>;

public sealed class AppendFormEventsHandler(TenantDbContext db, TimeProvider time, VisitorIdentity visitor, IFormSignals signals)
    : ICommandHandler<AppendFormEvents, Unit>
{
    public async Task<CommandResult<Unit>> Handle(AppendFormEvents c, CancellationToken ct)
    {
        var events = c.Events;

        // Several people may write to one form. The row lock makes the checks and the insert
        // one step, and a submit waits for it (it updates the same row).
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var form = await db.Forms.FromSql($"SELECT * FROM forms WHERE share_token = {c.Token} FOR UPDATE")
            .ReachableIn(c.TenantId, c.User)
            .Select(x => new { x.Id, x.SubmittedAt }).FirstOrDefaultAsync(ct);
        if (form is null) return new CommandResult<Unit>.NotFound("Form");
        if (form.SubmittedAt is not null) return new CommandResult<Unit>.Conflict("This form was already submitted.");
        if (Invalid(events) is { } invalid) return invalid;

        var seqs = events.Select(e => e.Seq!.Value).ToArray();
        var stored = await db.RespondentEvents.CountAsync(x => x.FormId == form.Id, ct);
        var taken = await db.RespondentEvents.AsNoTracking()
            .Where(x => x.FormId == form.Id && seqs.Contains(x.Seq!.Value)).ToDictionaryAsync(x => x.Seq!.Value, ct);
        // A taken seq is a resend when it holds the same event. Otherwise someone else wrote it
        // first, and the browser must renumber: skipping the event would lose an answer.
        if (events.Any(e => taken.TryGetValue(e.Seq!.Value, out var x) && !IsResend(x, e)))
            return new CommandResult<Unit>.Conflict("Someone else changed this form. Load the new events and send yours again.");
        if (stored + seqs.Length - taken.Count > FormEventLimits.PerForm)
            return new CommandResult<Unit>.BadRequest($"A form stores at most {FormEventLimits.PerForm} events.");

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
            """, ct);
        await transaction.CommitAsync(ct);
        if (seqs.Length > taken.Count) signals.Publish(new FormSignal(c.TenantId, form.Id, seqs.Max()));
        return new Unit();
    }

    // Not the visitor: a resend may come from a browser whose first cookie was never stored.
    // Postgres keeps microseconds, so the stored time can be slightly earlier.
    private static bool IsResend(FormEvent stored, FormEventInput sent) =>
        stored.Type == sent.Type
        && (stored.ClientAt - sent.At!.Value.UtcDateTime).Duration() < TimeSpan.FromMilliseconds(1)
        && JsonNode.DeepEquals(JsonNode.Parse(stored.PayloadJson), JsonNode.Parse(sent.Payload.GetRawText()));

    // Checks the request attributes cannot express: they span the batch or read the JSON.
    private static CommandResult<Unit>.Invalid? Invalid(List<FormEventInput> events)
    {
        if (events.Select(e => e.Seq).Distinct().Count() != events.Count)
            return new("events", ["Each seq may appear only once in a batch."]);
        for (var i = 0; i < events.Count; i++)
        {
            var payload = events[i].Payload;
            if (payload.ValueKind == JsonValueKind.Undefined)
                return new($"events[{i}].payload", ["The Payload field is required."]);
            if (payload.ValueKind != JsonValueKind.Object)
                return new($"events[{i}].payload", ["The payload must be a JSON object."]);
            if (Encoding.UTF8.GetByteCount(payload.GetRawText()) > FormEventLimits.PayloadBytes)
                return new($"events[{i}].payload", ["The payload may be at most 64 KB."]);
        }
        return null;
    }
}
