using System.Text.Json;
using FormBuilder.Api.Data;
using FormBuilder.Api.Json;

namespace FormBuilder.Api.Api;

public record FormTypeDto(
    Guid Id, string Title, JsonElement FormJson, DateTime CreatedAt, DateTime UpdatedAt)
{
    public static FormTypeDto From(FormType t) =>
        new(t.Id, t.Title, ApiJson.Parse(t.FormJson), t.CreatedAt, t.UpdatedAt);
}

// The API name surveyJsonSnapshot differs from the form_json_snapshot column;
// the frontend reads it under this name.
public record FormDto(
    Guid Id,
    Guid FormTypeId,
    FormTypeDto FormType,
    string Name,
    Guid ShareToken,
    JsonElement Answers,
    JsonElement Metrics,
    DateTime? StartedAt,
    DateTime? SubmittedAt,
    JsonElement SurveyJsonSnapshot,
    bool IsPublic,
    bool IsPublicResponse,
    bool CanBePublic,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public static FormDto From(Form q) => new(
        q.Id, q.FormTypeId, FormTypeDto.From(q.FormType), q.Name, q.ShareToken,
        ApiJson.Parse(q.AnswersJson), ApiJson.Parse(q.MetricsJson), q.StartedAt, q.SubmittedAt,
        ApiJson.Parse(q.FormJsonSnapshot), q.IsPublic, q.IsPublicResponse, q.CanBePublic, q.CreatedAt, q.UpdatedAt);
}

// What a visitor without an account may see of a public form. Never add the share
// token, answers or owner here.
public record PublicFormSummaryDto(Guid Id, string Title, string Name, DateTime CreatedAt);

public record PublicFormDto(Guid Id, string Title, string Name, DateTime CreatedAt, JsonElement FormJson)
{
    public static PublicFormDto From(Form q) =>
        new(q.Id, q.FormType.Title, q.Name, q.CreatedAt, ApiJson.Parse(q.FormType.FormJson));
}

// What a visitor sees of every form and battery, private ones included: which ones exist
// and how far they are. Never add a share token (a battery's slots have one each too),
// answers, metrics or the owner here.
public record PublicFormInstanceDto(
    Guid Id, string FormTypeTitle, string Name, DateTime? StartedAt, DateTime? SubmittedAt, bool IsPublic, DateTime CreatedAt);

public record PublicBatterySlotDto(string FormTypeTitle, DateTime? StartedAt, DateTime? SubmittedAt);

public record PublicBatteryInstanceDto(
    Guid Id, string BatteryTypeTitle, string Name, List<PublicBatterySlotDto> Forms, bool IsComplete, DateTime CreatedAt);

// The key to one visitor's own copy of a public form.
public record PublicResponseDto(Guid ShareToken);

public record BatteryTypeDto(
    Guid Id, string Title, string? Description, List<Guid> FormTypeIds,
    DateTime CreatedAt, DateTime UpdatedAt)
{
    public static BatteryTypeDto From(BatteryType t) =>
        new(t.Id, t.Title, t.Description, t.FormTypeIds, t.CreatedAt, t.UpdatedAt);
}

public record BatterySlotDto(
    int? Order, Guid FormId, Guid ShareToken, string FormTypeName, DateTime? StartedAt, DateTime? SubmittedAt);

public record BatteryDto(
    Guid Id,
    Guid BatteryTypeId,
    string BatteryTypeName,
    string Name,
    Guid ShareToken,
    List<BatterySlotDto> Forms,
    bool IsComplete,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    // Expects BatteryType and Forms.FormType to be loaded.
    public static BatteryDto From(Battery b)
    {
        var slots = b.Forms
            .OrderBy(q => q.BatteryOrder)
            .Select(q => new BatterySlotDto(q.BatteryOrder, q.Id, q.ShareToken, q.FormType.Title, q.StartedAt, q.SubmittedAt))
            .ToList();
        var complete = slots.Count > 0 && slots.All(s => s.SubmittedAt is not null);
        return new(b.Id, b.BatteryTypeId, b.BatteryType.Title, b.Name, b.ShareToken, slots, complete,
            b.CreatedAt, b.UpdatedAt);
    }
}

public record PriorAnswersDto(JsonElement Answers);

public record FormEventDto(int Seq, string Type, DateTime At, JsonElement Payload)
{
    public static FormEventDto From(FormEvent e) => new(e.Seq, e.Type, e.ClientAt, ApiJson.Parse(e.PayloadJson));
}

public record HealthDto(string Status);

// One form on the activity page: the form, when it last changed, and its newest events.
public record FormActivityDto(
    Guid FormId,
    string Name,
    Guid FormTypeId,
    string FormTypeTitle,
    DateTime? StartedAt,
    DateTime? SubmittedAt,
    DateTime LastAt,
    int EventCount,
    List<FormEventDto> Events);
