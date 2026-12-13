using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace FormBuilder.Api.Api;

// Request bodies. AddValidation() checks the attributes before a handler runs and
// returns a 400 validation problem. On PATCH a null or missing property means
// "leave unchanged". Checks that need the database live in the handlers.
// The OpenAPI schema marks a parameter required when it has no default, so
// only [Required] parameters go without "= null".

public record RenameTenantRequest([Required, MaxLength(256)] string? Name);

// Public when IsPublic is not sent.
public record CreateFormTypeRequest(
    [Required, MaxLength(255)] string? Title,
    JsonElement? FormJson = null,
    bool? IsPublic = null);

public record UpdateFormTypeRequest(
    [NotBlank, MaxLength(255)] string? Title = null,
    JsonElement? FormJson = null,
    bool? IsPublic = null);

public record CreateFormRequest(
    [Required] Guid? FormTypeId,
    [MaxLength(255)] string? Name = null,
    JsonElement? Answers = null,
    JsonElement? Metrics = null);

public record UpdateFormRequest(
    Guid? FormTypeId = null,
    [MaxLength(255)] string? Name = null,
    JsonElement? Answers = null,
    JsonElement? Metrics = null);

// What the holder of a share token may change besides the answers.
public record RenameRequest([MaxLength(255)] string? Name = null);

public record SubmitFormRequest(JsonElement? Answers = null, JsonElement? Metrics = null);

public record AppendFormEventsRequest(
    [Required, MaxLength(FormEventLimits.BatchSize, ErrorMessage = "A batch holds at most 500 events.")]
    List<FormEventInput>? Events);

public record FormEventInput(
    [Required, Range(0, int.MaxValue)] int? Seq,
    [Required, AllowedValues("started", "value_changed", "page_changed", "jumped", "completed", "opened", "closed",
        ErrorMessage = "The Type field must be started, value_changed, page_changed, jumped, completed, opened or closed.")]
    string? Type,
    [Required] DateTimeOffset? At,
    // Not nullable: a nullable JsonElement in a nested record has no schema type, which
    // the generated frontend types cannot use. The handler reports a missing payload.
    JsonElement Payload);

// Guesses until measured against real forms: the share token is the only protection
// on the append endpoint, so these stop one link from filling the table.
public static class FormEventLimits
{
    public const int BatchSize = 500;
    public const int PerForm = 5000;
    public const int PayloadBytes = 64 * 1024;
}

// A blank Description clears it.
public record CreateBatteryTypeRequest(
    [Required, MaxLength(255)] string? Title,
    string? Description = null,
    List<Guid>? FormTypeIds = null);

public record UpdateBatteryTypeRequest(
    [NotBlank, MaxLength(255)] string? Title = null,
    string? Description = null,
    List<Guid>? FormTypeIds = null);

public record CreateBatteryRequest(
    [Required] Guid? BatteryTypeId,
    [MaxLength(255)] string? Name = null);

// Null passes (the property was not sent); an empty or whitespace string fails.
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class NotBlankAttribute() : ValidationAttribute("The {0} field may not be blank.")
{
    public override bool IsValid(object? value) => value is not string s || !string.IsNullOrWhiteSpace(s);
}

public static class RequestText
{
    public static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static string Json(JsonElement? value, string fallback) =>
        value is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } v ? v.GetRawText() : fallback;
}
