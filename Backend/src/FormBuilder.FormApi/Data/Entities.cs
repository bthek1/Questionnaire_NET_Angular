namespace FormBuilder.FormApi.Data;

// A tenant as the forms know it: an id and a database. Its name and its users are on the auth side.
public class RegisteredTenant
{
    public Guid Id { get; set; }
    // Set when its own database is ready to use (TenantProvisioner).
    public DateTime? ProvisionedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

// A share link from before the link named its tenant (/take/:token).
public class OldShareLink
{
    public const string Form = "form";
    public const string Battery = "battery";

    public Guid Token { get; set; }
    public Guid TenantId { get; set; }
    public string Kind { get; set; } = "";
}

// JSON columns are held as raw jsonb text. The API passes SurveyJS documents
// through untouched, so there is no reason to model their shape here.

public class FormType : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string FormJson { get; set; } = "{}";
    // Forms inherit the tenant of their type.
    public Guid TenantId { get; set; }
    // Private: only the tenant's users reach the forms of this type, even with a share token.
    // Read at each request, so a change also applies to the forms that exist already.
    public bool IsPublic { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class Form : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FormTypeId { get; set; }
    public FormType FormType { get; set; } = null!;
    public Guid? BatteryId { get; set; }
    public Battery? Battery { get; set; }
    public int? BatteryOrder { get; set; }
    public string Name { get; set; } = "";
    public Guid ShareToken { get; set; } = Guid.NewGuid();
    public string AnswersJson { get; set; } = "{}";
    public string FormJsonSnapshot { get; set; } = "{}";
    public string MetricsJson { get; set; } = "{}";
    // Set when the first event is stored: the form is in progress until SubmittedAt.
    public DateTime? StartedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    // Set at submit when the form has an event log (FormEventCheck); null otherwise.
    public bool? EventsMatch { get; set; }
    public int? EventGaps { get; set; }
    // Made on the tenant's public page, directly or as a slot of a battery. Such a form can be renamed by its share token, and
    // its answers never pre-fill another form.
    public bool CreatedByVisitor { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class BatteryType : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public List<Guid> FormTypeIds { get; set; } = [];
    // Batteries inherit the tenant of their type.
    public Guid TenantId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class Battery : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BatteryTypeId { get; set; }
    public BatteryType BatteryType { get; set; } = null!;
    public string Name { get; set; } = "";
    public Guid ShareToken { get; set; } = Guid.NewGuid();
    public List<Form> Forms { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

// A message for RabbitMQ, stored in the transaction of the change it reports, so a crash
// between the commit and the publish cannot lose it. OutboxDispatcher publishes it.
public class OutboxMessage
{
    // Also the message id on the broker.
    public Guid Id { get; set; }
    // The routing key.
    public string Type { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
}

// One command, written in the transaction of the command. Append-only. Three kinds of rows
// (issue #31):
// - Owner edits (issue #26), written by CommandAudit: UserId is set. Changes holds old and new
//   values of small fields only: sizes for form_json, and only the name of answers and metrics.
// - Visitor writes (a create on the public page, a submit): no UserId, a VisitorId. Same Changes rules.
// - Respondent commands (RespondentCommands): one per interaction in the survey, with Seq,
//   ClientAt and Payload. The payload holds answer values, so GET /api/command-log never returns it.
public class CommandLogEntry
{
    public const string Created = "created";
    public const string Updated = "updated";
    public const string Deleted = "deleted";
    public const string Recorded = "recorded";

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TenantId { get; set; }
    public DateTime At { get; set; }
    // The `sub` of the access token. The email is on the auth side. Null for a visitor.
    public Guid? UserId { get; set; }
    // The browser (VisitorIdentity) of a visitor or respondent row. Never returned raw.
    public Guid? VisitorId { get; set; }
    // Respondent rows only: the browser's number, unique per form, which makes a resend idempotent.
    public int? Seq { get; set; }
    // Respondent rows only: when the browser recorded it.
    public DateTime? ClientAt { get; set; }
    // Respondent rows only: the event payload of Frontend/forms/src/app/lib/form-events.ts.
    public string? PayloadJson { get; set; }
    public string Command { get; set; } = "";
    // form_type, battery_type, form or battery.
    public string Entity { get; set; } = "";
    public Guid EntityId { get; set; }
    public string Action { get; set; } = "";
    // The title or name of the row at the time, so a deleted row still has a name.
    public string Label { get; set; } = "";
    public string ChangesJson { get; set; } = "{}";
}

// The command name of each respondent event type. The wire still carries the event types until
// issue #31 Phase 3.
public static class RespondentCommands
{
    public static readonly IReadOnlyDictionary<string, string> ByEventType = new Dictionary<string, string>
    {
        ["started"] = "StartForm",
        ["value_changed"] = "ChangeAnswer",
        ["page_changed"] = "ChangePage",
        ["jumped"] = "JumpTo",
        ["completed"] = "CompleteForm",
        ["opened"] = "OpenForm",
        ["closed"] = "CloseForm",
    };

    public static readonly IReadOnlyDictionary<string, string> EventTypeOf =
        ByEventType.ToDictionary(x => x.Value, x => x.Key);
}
