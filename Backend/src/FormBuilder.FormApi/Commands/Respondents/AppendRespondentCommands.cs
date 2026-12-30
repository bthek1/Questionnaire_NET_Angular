using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Commands.Respondents;

/// <summary>
/// Appends a batch of the respondent's commands. Idempotent on (form, seq): a resent batch skips
/// what is stored. See Frontend/forms/src/app/lib/respondent-commands.ts for the commands.
/// </summary>
public sealed record AppendRespondentCommands(Guid Token, List<RespondentCommandInput> Commands, Guid TenantId, ClaimsPrincipal User) : ICommand<Unit>, ISelfLoggedCommand;

public sealed class AppendRespondentCommandsHandler(TenantDbContext db, TimeProvider time, VisitorIdentity visitor, IFormSignals signals)
    : ICommandHandler<AppendRespondentCommands, Unit>
{
    public async Task<CommandResult<Unit>> Handle(AppendRespondentCommands c, CancellationToken ct)
    {
        var events = c.Commands;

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
        var stored = await db.RespondentLog.CountAsync(x => x.EntityId == form.Id, ct);
        var taken = await db.RespondentLog.AsNoTracking()
            .Where(x => x.EntityId == form.Id && seqs.Contains(x.Seq!.Value)).ToDictionaryAsync(x => x.Seq!.Value, ct);
        // A taken seq is a resend when it holds the same event. Otherwise someone else wrote it
        // first, and the browser must renumber: skipping the event would lose an answer.
        if (events.Any(e => taken.TryGetValue(e.Seq!.Value, out var x) && !IsResend(x, e)))
            return new CommandResult<Unit>.Conflict("Someone else changed this form. Load the new commands and send yours again.");
        if (stored + seqs.Length - taken.Count > RespondentLimits.PerForm)
            return new CommandResult<Unit>.BadRequest($"A form stores at most {RespondentLimits.PerForm} commands.");
        if (await IsFull(form.Id, events.Where(e => !taken.ContainsKey(e.Seq!.Value)), ct))
            return new CommandResult<Unit>.BadRequest($"A form stores at most {RespondentLimits.LogBytes / 1024 / 1024} MB of changes.");

        var commands = events.Select(e => e.Command!).ToArray();
        var ids = events.Select(_ => Guid.CreateVersion7()).ToArray();
        var payloads = events.Select(e => e.Payload.GetRawText()).ToArray();
        var ats = events.Select(e => e.At!.Value.UtcDateTime).ToArray();
        var now = time.GetUtcNowMicros();
        var visitorId = visitor.GetOrCreate();

        // Each event is a respondent command in command_log. A retried batch skips the seqs
        // already stored, and the first stored event marks the form as started. One statement
        // keeps the append fast (issue #31: the live sync p95).
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH inserted AS (
                INSERT INTO command_log (id, tenant_id, at, visitor_id, command, entity, entity_id, action, label,
                                         changes_json, seq, client_at, payload_json)
                SELECT u.id, {c.TenantId}, {now}, {visitorId}::uuid, u.command, {AuditEntity.Form}, f.id,
                       {CommandLogEntry.Recorded}, f.name, {"{}"}::jsonb, u.seq, u.at, u.payload::jsonb
                FROM forms AS f, unnest({ids}, {seqs}, {commands}, {payloads}, {ats}) AS u(id, seq, command, payload, at)
                WHERE f.id = {form.Id} AND f.submitted_at IS NULL
                ON CONFLICT (entity_id, seq) WHERE seq IS NOT NULL DO NOTHING
                RETURNING seq)
            UPDATE forms SET started_at = {now}
            WHERE id = {form.Id} AND started_at IS NULL AND EXISTS (SELECT 1 FROM inserted)
            """, ct);
        await transaction.CommitAsync(ct);
        if (seqs.Length > taken.Count) signals.Publish(new FormSignal(c.TenantId, form.Id, seqs.Max()));
        return new Unit();
    }

    private async Task<bool> IsFull(Guid formId, IEnumerable<RespondentCommandInput> added, CancellationToken ct)
    {
        var sizes = added.Select(Size).ToList();
        if (!sizes.Any(s => s > RespondentLimits.LargePayloadBytes)) return false;
        var stored = await db.Database.SqlQuery<long>($"""
            SELECT coalesce(sum(octet_length(payload_json::text)), 0)::bigint AS "Value"
            FROM command_log WHERE entity_id = {formId} AND seq IS NOT NULL
            """).SingleAsync(ct);
        return stored + sizes.Sum(s => (long)s) > RespondentLimits.LogBytes;
    }

    private static int Size(RespondentCommandInput e) => Encoding.UTF8.GetByteCount(e.Payload.GetRawText());

    // Not the visitor: a resend may come from a browser whose first cookie was never stored.
    // Postgres keeps microseconds, so the stored time can be slightly earlier.
    private static bool IsResend(CommandLogEntry stored, RespondentCommandInput sent) =>
        stored.Command == sent.Command
        && (stored.ClientAt!.Value - sent.At!.Value.UtcDateTime).Duration() < TimeSpan.FromMilliseconds(1)
        && JsonNode.DeepEquals(JsonNode.Parse(stored.PayloadJson!), JsonNode.Parse(sent.Payload.GetRawText()));

    // Checks the request attributes cannot express: they span the batch or read the JSON.
    private static CommandResult<Unit>.Invalid? Invalid(List<RespondentCommandInput> events)
    {
        if (events.Select(e => e.Seq).Distinct().Count() != events.Count)
            return new("commands", ["Each seq may appear only once in a batch."]);
        for (var i = 0; i < events.Count; i++)
        {
            var payload = events[i].Payload;
            if (payload.ValueKind == JsonValueKind.Undefined)
                return new($"commands[{i}].payload", ["The Payload field is required."]);
            if (payload.ValueKind != JsonValueKind.Object)
                return new($"commands[{i}].payload", ["The payload must be a JSON object."]);
            if (Size(events[i]) > RespondentLimits.PayloadBytes)
                return new($"commands[{i}].payload", [$"The payload may be at most {RespondentLimits.PayloadBytes / 1024 / 1024} MB."]);
        }
        return null;
    }
}
