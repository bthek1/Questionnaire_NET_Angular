namespace QuestionnaireBuilder.Api.Data;

public interface ITimestamped
{
    DateTime CreatedAt { get; set; }
    DateTime UpdatedAt { get; set; }
}

// JSON columns are held as raw jsonb text. The API passes SurveyJS documents
// through untouched, so there is no reason to model their shape here.

public class QuestionnaireType : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int? OwnerId { get; set; }
    public string Title { get; set; } = "";
    public string QuestionnaireJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class Questionnaire : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuestionnaireTypeId { get; set; }
    public QuestionnaireType QuestionnaireType { get; set; } = null!;
    public Guid? BatteryId { get; set; }
    public Battery? Battery { get; set; }
    public int? BatteryOrder { get; set; }
    public string Name { get; set; } = "";
    public Guid ShareToken { get; set; } = Guid.NewGuid();
    public string AnswersJson { get; set; } = "{}";
    public string QuestionnaireJsonSnapshot { get; set; } = "{}";
    public string MetricsJson { get; set; } = "{}";
    public DateTime? SubmittedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class BatteryType : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int? OwnerId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string QuestionnaireTypeIds { get; set; } = "[]";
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
    public List<Questionnaire> Questionnaires { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
