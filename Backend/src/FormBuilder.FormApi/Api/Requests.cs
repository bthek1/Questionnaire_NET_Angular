using System.ComponentModel.DataAnnotations;
using System.Text.Json;

using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// Request bodies. [ApiController] checks the attributes before an action runs and
// returns a 400 validation problem (ApiControllers). On PATCH a null or missing property means
// "leave unchanged". Checks that need the database live in the handlers.
// The OpenAPI schema marks a parameter required when it has no default, so
// only [Required] parameters go without "= null".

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

public record AppendRespondentCommandsRequest(
    [Required, MaxLength(RespondentLimits.BatchSize, ErrorMessage = "A batch holds at most 500 commands.")]
    List<RespondentCommandInput>? Commands);

public record RespondentCommandInput(
    [Required, Range(0, int.MaxValue)] int? Seq,
    [Required, AllowedValues(RespondentCommands.Start, RespondentCommands.ChangeAnswer, RespondentCommands.ChangePage,
        RespondentCommands.JumpTo, RespondentCommands.Complete, RespondentCommands.Open, RespondentCommands.Close,
        ErrorMessage = "The Command field must be StartForm, ChangeAnswer, ChangePage, JumpTo, CompleteForm, OpenForm or CloseForm.")]
    string? Command,
    [Required] DateTimeOffset? At,
    // Not nullable: a nullable JsonElement in a nested record has no schema type, which
    // the generated frontend types cannot use. The handler reports a missing payload.
    JsonElement Payload);

// At most 100 of each: with their sizes the database reads them all, also what does not fit.
public record OfflineContentRequest(
    [Required, MaxLength(100)] List<OfflineTypeRef>? Types,
    [Required, MaxLength(100)] List<OfflineFormRef>? Forms);

public record OfflineTypeRef([Required] Guid? Tenant, [Required] Guid? Id);

// After: the newest command that the phone has, null for none.
public record OfflineFormRef([Required] Guid? Tenant, [Required] Guid? Token, int? After = null);

// Guesses until measured against real forms: the share token is the only protection
// on the append endpoint, so these stop one link from filling the table.
public static class RespondentLimits
{
    public const int BatchSize = 500;
    public const int PerForm = 5000;
    // A file of 5 MB (MAX_FILE_BYTES in Frontend/forms/src/app/lib/answer-limits.ts) is 6.7 MB as base64 text.
    public const int PayloadBytes = 7 * 1024 * 1024;
    // All payloads of a form that receives a payload over LargePayloadBytes. Smaller ones are
    // bounded by PerForm alone, so a normal append never has to add up the log.
    public const int LargePayloadBytes = 64 * 1024;
    public const int LogBytes = 50 * 1024 * 1024;
    // A submit holds every answer again, so it must accept what the log accepted.
    public const int SubmitBytes = 60 * 1024 * 1024;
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
