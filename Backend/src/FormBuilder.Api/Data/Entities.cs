namespace FormBuilder.Api.Data;

public interface ITimestamped
{
    DateTime CreatedAt { get; set; }
    DateTime UpdatedAt { get; set; }
}

// JSON columns are held as raw jsonb text. The API passes SurveyJS documents
// through untouched, so there is no reason to model their shape here.

public class FormType : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string FormJson { get; set; } = "{}";
    // Null only for rows made before accounts existed. Nobody sees them until
    // `create-user` claims them. Forms inherit the owner of their type.
    public Guid? OwnerId { get; set; }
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
    // Visitors without an account can open and start it (StartForm). Each one fills in
    // a separate copy, so this form never takes their answers. IsPublicResponse marks
    // every form a visitor made: a started copy, a created form or a created battery's slot.
    public bool IsPublic { get; set; }
    public bool IsPublicResponse { get; set; }
    // A battery slot belongs to its battery's order, and a response is one visitor's answers.
    public bool CanBePublic => BatteryId is null && !IsPublicResponse;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class BatteryType : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public List<Guid> FormTypeIds { get; set; } = [];
    // As on FormType. Batteries inherit the owner of their type.
    public Guid? OwnerId { get; set; }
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

// Append-only: rows are never updated. Two writers share the table:
// - The respondent's browser (Frontend/src/app/lib/form-events.ts) numbers its events with
//   Seq, unique per form, so a retried batch stores nothing twice. This is the log that
//   fold and the replay read: AppDbContext.RespondentEvents.
// - The server writes one Created and one Submitted event per form, in the transaction
//   that makes the change. They have no Seq, so they cannot take a number from the browser.
public class FormEvent
{
    public const string Created = "created";
    public const string Submitted = "submitted";

    public long Id { get; set; }
    public Guid FormId { get; set; }
    public int? Seq { get; set; }
    public string Type { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    // On a server event, the same as ServerAt.
    public DateTime ClientAt { get; set; }
    public DateTime ServerAt { get; set; }
    // The browser that caused the event (VisitorIdentity). Null when the event is older than
    // the column or was written outside a web request.
    public Guid? VisitorId { get; set; }
}
