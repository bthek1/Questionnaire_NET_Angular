using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace FormBuilder.Api.Api;

// Request bodies. AddValidation() checks the attributes before a handler runs and
// returns a 400 validation problem. On PATCH a null or missing property means
// "leave unchanged". Checks that need the database live in the handlers.

public record CreateFormTypeRequest(
    [Required, MaxLength(255)] string? Title,
    JsonElement? FormJson);

public record UpdateFormTypeRequest(
    [NotBlank, MaxLength(255)] string? Title,
    JsonElement? FormJson);

public record CreateFormRequest(
    [Required] Guid? FormTypeId,
    [MaxLength(255)] string? Name,
    JsonElement? Answers,
    JsonElement? Metrics);

public record UpdateFormRequest(
    Guid? FormTypeId,
    [MaxLength(255)] string? Name,
    JsonElement? Answers,
    JsonElement? Metrics);

public record SubmitFormRequest(JsonElement? Answers, JsonElement? Metrics);

// A blank Description clears it.
public record CreateBatteryTypeRequest(
    [Required, MaxLength(255)] string? Title,
    string? Description,
    List<Guid>? FormTypeIds);

public record UpdateBatteryTypeRequest(
    [NotBlank, MaxLength(255)] string? Title,
    string? Description,
    List<Guid>? FormTypeIds);

public record CreateBatteryRequest(
    [Required] Guid? BatteryTypeId,
    [MaxLength(255)] string? Name);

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
