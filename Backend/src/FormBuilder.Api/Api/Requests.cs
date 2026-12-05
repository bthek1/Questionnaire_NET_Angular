using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace FormBuilder.Api.Api;

// Request bodies. AddValidation() checks the attributes before a handler runs and
// returns a 400 validation problem. On PATCH a null or missing property means
// "leave unchanged". Checks that need the database live in the handlers.
// The OpenAPI schema marks a parameter required when it has no default, so
// only [Required] parameters go without "= null".

public record CreateFormTypeRequest(
    [Required, MaxLength(255)] string? Title,
    JsonElement? FormJson = null);

public record UpdateFormTypeRequest(
    [NotBlank, MaxLength(255)] string? Title = null,
    JsonElement? FormJson = null);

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

public record SubmitFormRequest(JsonElement? Answers = null, JsonElement? Metrics = null);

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
