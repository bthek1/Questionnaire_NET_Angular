using System.Text.Json;
using QuestionnaireBuilder.Api.Data;
using QuestionnaireBuilder.Api.Json;

namespace QuestionnaireBuilder.Api.Api;

// Property order matches the DRF serializer field order.

public record QuestionnaireTypeDto(
    Guid Id, string Title, JsonElement QuestionnaireJson, DateTime CreatedAt, DateTime UpdatedAt)
{
    public static QuestionnaireTypeDto From(QuestionnaireType t) =>
        new(t.Id, t.Title, ApiJson.Parse(t.QuestionnaireJson), t.CreatedAt, t.UpdatedAt);
}

// The API name surveyJsonSnapshot predates the questionnaire_json column rename;
// the frontend still reads it under this name.
public record QuestionnaireDto(
    Guid Id,
    Guid QuestionnaireTypeId,
    QuestionnaireTypeDto QuestionnaireType,
    string Name,
    Guid ShareToken,
    JsonElement Answers,
    JsonElement Metrics,
    DateTime? SubmittedAt,
    JsonElement SurveyJsonSnapshot,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public static QuestionnaireDto From(Questionnaire q) => new(
        q.Id, q.QuestionnaireTypeId, QuestionnaireTypeDto.From(q.QuestionnaireType), q.Name, q.ShareToken,
        ApiJson.Parse(q.AnswersJson), ApiJson.Parse(q.MetricsJson), q.SubmittedAt,
        ApiJson.Parse(q.QuestionnaireJsonSnapshot), q.CreatedAt, q.UpdatedAt);
}

public record BatteryTypeDto(
    Guid Id, string Title, string? Description, JsonElement QuestionnaireTypeIds,
    DateTime CreatedAt, DateTime UpdatedAt)
{
    public static BatteryTypeDto From(BatteryType t) =>
        new(t.Id, t.Title, t.Description, ApiJson.Parse(t.QuestionnaireTypeIds), t.CreatedAt, t.UpdatedAt);
}

public record BatterySlotDto(
    int? Order, Guid QuestionnaireId, Guid ShareToken, string QuestionnaireTypeName, DateTime? SubmittedAt);

public record BatteryDto(
    Guid Id,
    Guid BatteryTypeId,
    string BatteryTypeName,
    string Name,
    Guid ShareToken,
    List<BatterySlotDto> Questionnaires,
    bool IsComplete,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    // Expects BatteryType and Questionnaires.QuestionnaireType to be loaded.
    public static BatteryDto From(Battery b)
    {
        var slots = b.Questionnaires
            .OrderBy(q => q.BatteryOrder)
            .Select(q => new BatterySlotDto(q.BatteryOrder, q.Id, q.ShareToken, q.QuestionnaireType.Title, q.SubmittedAt))
            .ToList();
        var complete = slots.Count > 0 && slots.All(s => s.SubmittedAt is not null);
        return new(b.Id, b.BatteryTypeId, b.BatteryType.Title, b.Name, b.ShareToken, slots, complete,
            b.CreatedAt, b.UpdatedAt);
    }
}
