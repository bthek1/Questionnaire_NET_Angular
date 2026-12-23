using System.Security.Claims;
using System.Text.Json;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;
using FormBuilder.FormApi.Messaging;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Commands.Forms;

/// <summary>Stores the answers and metrics once. A second submit is a conflict.</summary>
public sealed record SubmitForm(Guid Token, JsonElement? Answers, JsonElement? Metrics, Guid TenantId, ClaimsPrincipal User) : ICommand<FormDto>, ISelfLoggedCommand;

public sealed class SubmitFormHandler(
    TenantDbContext db, IConfiguration config, TimeProvider time, VisitorIdentity visitor, Outbox outbox, IFormSignals signals, ILoggerFactory logs)
    : ICommandHandler<SubmitForm, FormDto>
{
    // The email to the owner about a submit.
    private const string SubmittedSubject = "A form was submitted";
    private const string SubmittedText = "Someone submitted one of your forms. Open the results:";
    // The fields of the command_log row, by name only, as for an owner's edit.
    private const string SubmittedChanges = """{"answers":{},"metrics":{}}""";

    public async Task<CommandResult<FormDto>> Handle(SubmitForm c, CancellationToken ct)
    {
        if (!await db.Forms.ReachableIn(c.TenantId, c.User).AnyAsync(x => x.ShareToken == c.Token, ct))
            return new CommandResult<FormDto>.NotFound("Form");

        var answers = RequestText.Json(c.Answers, "{}");
        var metrics = RequestText.Json(c.Metrics, "{}");
        var now = time.GetUtcNowMicros();
        // After the 404: a request for a missing form sets no visitor cookie.
        var visitorId = visitor.GetOrCreate();
        var results = $"{(config["FRONTEND_URL"] ?? "http://localhost:4200").TrimEnd('/')}/forms/";

        // One conditional UPDATE, so two concurrent submits cannot both win. The command_log
        // row and the outbox message are in the same statement: they exist exactly when the
        // submit did. The payload is a TenantNotice.
        // Raw SQL because EF 10 ExecuteUpdate cannot set a column from a navigation.
        var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH submitted AS (
                UPDATE forms AS q
                SET answers_json = {answers}::jsonb,
                    metrics_json = {metrics}::jsonb,
                    form_json_snapshot = t.form_json,
                    submitted_at = {now},
                    updated_at = {now}
                FROM form_types AS t
                WHERE t.id = q.form_type_id AND q.share_token = {c.Token} AND q.submitted_at IS NULL
                RETURNING q.id, q.name),
            message AS (
                INSERT INTO outbox_messages (id, type, payload_json, created_at)
                SELECT {Guid.CreateVersion7()}, {Topology.NotifyKey},
                       jsonb_build_object('tenantId', {c.TenantId}, 'subject', {SubmittedSubject}::text, 'text', {SubmittedText}::text, 'link', {results}::text || id || '/results'), {now}
                FROM submitted WHERE {outbox.Enabled})
            INSERT INTO command_log (id, tenant_id, at, visitor_id, command, entity, entity_id, action, label, changes_json)
            SELECT {Guid.CreateVersion7()}, {c.TenantId}, {now}, {visitorId}::uuid, {nameof(SubmitForm)}, {AuditEntity.Form}, id,
                   {CommandLogEntry.Updated}, name, {SubmittedChanges}::jsonb
            FROM submitted
            """, ct);
        if (updated == 0) return new CommandResult<FormDto>.Conflict("This form was already submitted.");

        // The statement has committed: only now may a signal announce it.
        var form = FormDto.From(await FormRules.WithType(db).SingleAsync(x => x.ShareToken == c.Token, ct));
        signals.Publish(new FormSignal(c.TenantId, form.Id, Seq: null, Submitted: true));
        await FormEventCheck.RecordAsync(db, form.Id, answers, logs.CreateLogger("FormBuilder.FormApi.FormEvents"));
        return form;
    }
}
