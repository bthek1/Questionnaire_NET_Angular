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

    // For callers who do not own the form: which form it is and how far it is. The share
    // token reads and writes the answers, so it is blanked with them. The questions stay
    // only on a public form, which anyone may preview.
    public static FormDto ForVisitor(Form q)
    {
        var dto = From(q);
        return dto with
        {
            ShareToken = Guid.Empty, Answers = Blank, Metrics = Blank, SurveyJsonSnapshot = Blank,
            FormType = q.IsPublic ? dto.FormType : dto.FormType with { FormJson = Blank },
        };
    }

    private static readonly JsonElement Blank = ApiJson.Parse("{}");
}

public record FormCountDto(Guid FormTypeId, string Title, int Count);

// The key to one visitor's own copy of a public form. The id finds it in GET /api/forms.
public record PublicResponseDto(Guid Id, Guid ShareToken);

// What a visitor needs to pick a type: never the questions or the owner.
public record TypeOptionDto(Guid Id, string Title);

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

    // For callers who do not own the battery. Each slot has a share token too.
    public static BatteryDto ForVisitor(Battery b)
    {
        var dto = From(b);
        return dto with
        {
            ShareToken = Guid.Empty,
            Forms = [.. dto.Forms.Select(s => s with { ShareToken = Guid.Empty })],
        };
    }
}

public record PriorAnswersDto(JsonElement Answers);

// Visitor is the code of the browser that sent the event (VisitorIdentity.Code): per owner for
// the owner, per form for a respondent, so a respondent cannot follow a browser across forms.
// Null on events from before signatures were stored. Mine: the caller's own browser sent it.
public record FormEventDto(int Seq, string Type, DateTime At, JsonElement Payload, string? Visitor, bool Mine)
{
    // Respondent events only: a server event has no Seq.
    public static FormEventDto ForRespondent(FormEvent e, Guid? caller) => From(e, e.FormId, caller);

    public static FormEventDto ForOwner(FormEvent e, Guid ownerId, Guid? caller) => From(e, ownerId, caller);

    private static FormEventDto From(FormEvent e, Guid scope, Guid? caller) =>
        new(e.Seq!.Value, e.Type, e.ClientAt, ApiJson.Parse(e.PayloadJson),
            VisitorIdentity.Code(scope, e.VisitorId), e.VisitorId is not null && e.VisitorId == caller);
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
