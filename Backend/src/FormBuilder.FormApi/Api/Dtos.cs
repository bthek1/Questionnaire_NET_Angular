using System.Text.Json;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

public record FormTypeDto(
    Guid Id, string Title, JsonElement FormJson, bool IsPublic, DateTime CreatedAt, DateTime UpdatedAt)
{
    public static FormTypeDto From(FormType t) =>
        new(t.Id, t.Title, ApiJson.Parse(t.FormJson), t.IsPublic, t.CreatedAt, t.UpdatedAt);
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
    DateTime CreatedAt,
    DateTime UpdatedAt,
    Guid TenantId)
{
    public static FormDto From(Form q) => new(
        q.Id, q.FormTypeId, FormTypeDto.From(q.FormType), q.Name, q.ShareToken,
        ApiJson.Parse(q.AnswersJson), ApiJson.Parse(q.MetricsJson), q.StartedAt, q.SubmittedAt,
        ApiJson.Parse(q.FormJsonSnapshot), q.CreatedAt, q.UpdatedAt, q.FormType.TenantId);

    // For callers who do not own the form: which form it is and how far it is. Anyone may
    // fill in an open form of a public type, so its share token stays until it is submitted. The answers are
    // blank in both cases: an open form is read through its token.
    public static FormDto ForVisitor(Form q)
    {
        var dto = From(q);
        return dto with
        {
            ShareToken = q.SubmittedAt is null ? q.ShareToken : Guid.Empty, Answers = Blank, Metrics = Blank, SurveyJsonSnapshot = Blank,
            FormType = dto.FormType with { FormJson = Blank },
        };
    }

    private static readonly JsonElement Blank = ApiJson.Parse("{}");
}

public record FormCountDto(Guid FormTypeId, string Title, int Count);

// What anyone needs to pick a type: never the questions or the owner. A battery type is
// public when all its form types are.
public record TypeOptionDto(Guid Id, string Title, bool IsPublic, Guid TenantId);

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
    bool IsPublic,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    Guid TenantId)
{
    // Expects BatteryType and Forms.FormType to be loaded.
    public static BatteryDto From(Battery b)
    {
        var slots = b.Forms
            .OrderBy(q => q.BatteryOrder)
            .Select(q => new BatterySlotDto(q.BatteryOrder, q.Id, q.ShareToken, q.FormType.Title, q.StartedAt, q.SubmittedAt))
            .ToList();
        var complete = slots.Count > 0 && slots.All(s => s.SubmittedAt is not null);
        return new(b.Id, b.BatteryTypeId, b.BatteryType.Title, b.Name, b.ShareToken, slots, complete, b.Forms.All(q => q.FormType.IsPublic),
            b.CreatedAt, b.UpdatedAt, b.BatteryType.TenantId);
    }

    // For callers who do not own the battery. Each slot has a share token too, and the list
    // of forms gives the tokens of the open ones.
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

// One respondent row of command_log. Visitor is the code of the browser that sent it
// (VisitorIdentity.Code): per owner for the owner, per form for a respondent, so a respondent
// cannot follow a browser across forms. Null on rows from before signatures were stored.
// Mine: the caller's own browser sent it.
public record RespondentCommandDto(int Seq, string Command, DateTime At, JsonElement Payload, string? Visitor, bool Mine)
{
    public static RespondentCommandDto ForRespondent(CommandLogEntry e, Guid? caller) => From(e, e.EntityId, caller);

    public static RespondentCommandDto ForOwner(CommandLogEntry e, Guid tenantId, Guid? caller) => From(e, tenantId, caller);

    private static RespondentCommandDto From(CommandLogEntry e, Guid scope, Guid? caller) =>
        new(e.Seq!.Value, e.Command, e.ClientAt!.Value, ApiJson.Parse(e.PayloadJson!),
            VisitorIdentity.Code(scope, e.VisitorId), e.VisitorId is not null && e.VisitorId == caller);
}

// What a phone needs to know which forms and definitions it has to load (issue #32).
public record OfflineManifestDto(List<OfflineTypeDto> Types, List<OfflineFormDto> Forms, List<Guid> UnreadTenants);

// Version: when the type last changed.
public record OfflineTypeDto(Guid Id, Guid TenantId, string Title, DateTime Version);

// Seq: the newest command of its log, null before the first.
public record OfflineFormDto(Guid Token, Guid TenantId, Guid FormTypeId, string Name, DateTime CreatedAt, DateTime? StartedAt, int? Seq);

// Later: the type ids and tokens that did not fit into this answer.
public record OfflineContentDto(List<OfflineTypeContentDto> Types, List<OfflineFormContentDto> Forms, List<Guid> Later, List<Guid> UnreadTenants);

public record OfflineTypeContentDto(Guid Id, DateTime Version, JsonElement FormJson);

// Complete: false when the log goes on after these commands.
public record OfflineFormContentDto(Guid Token, List<RespondentCommandDto> Commands, bool Complete);

// A live stream message: the latest stored seq, or null when unknown. Submitted: the form is
// closed, and the stream ends.
public record FormSignalDto(int? Seq, bool Submitted);


// One form on the activity page: the form, when it last changed, and its newest respondent commands.
public record FormActivityDto(
    Guid FormId,
    string Name,
    Guid FormTypeId,
    string FormTypeTitle,
    DateTime? StartedAt,
    DateTime? SubmittedAt,
    DateTime LastAt,
    int CommandCount,
    List<RespondentCommandDto> Commands);

// The state of RabbitMQ at one moment. Rates are per second. Never holds a password.
public record BrokerDto(
    DateTime ReadAt,
    string Cluster,
    string Version,
    List<BrokerNodeDto> Nodes,
    List<BrokerConnectionDto> Connections,
    List<BrokerChannelDto> Channels,
    List<BrokerQueueDto> Queues,
    List<BrokerExchangeDto> Exchanges,
    List<BrokerSettingDto> Settings);

// An alarm means that RabbitMQ blocks every publisher until memory or disk space is back.
public record BrokerNodeDto(
    string Name, bool Running, long UptimeSeconds,
    long MemoryUsed, long MemoryLimit, bool MemoryAlarm,
    long DiskFree, long DiskFreeLimit, bool DiskAlarm);

public record BrokerConnectionDto(
    string Name, string Client, string User, string State, string Protocol, bool Tls,
    long Channels, long HeartbeatSeconds, DateTime? ConnectedAt, double ReceivedBytesRate, double SentBytesRate);

// Confirms: the broker confirms each publish. Prefetch 0 means no limit. Queues: the ones it
// consumes. Published: messages since it opened; RabbitMQ does not say to which exchange.
public record BrokerChannelDto(
    string Name, string Client, long Number, string State, bool Confirms,
    long Prefetch, List<string> Queues, long Unacknowledged, long Published, double PublishRate, double DeliverRate);

public record BrokerQueueDto(
    string Name, string Type, string State, bool Durable, bool Exclusive, bool AutoDelete,
    long Ready, long Unacknowledged, long Consumers, double PublishRate, double DeliverRate,
    List<BrokerSettingDto> Arguments);

public record BrokerExchangeDto(string Name, string Type, bool Durable, List<BrokerBindingDto> Bindings);

public record BrokerBindingDto(string RoutingKey, string Destination);

public record BrokerSettingDto(string Name, string Value);
