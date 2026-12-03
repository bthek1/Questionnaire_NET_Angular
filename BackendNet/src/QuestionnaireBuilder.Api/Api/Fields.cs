using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuestionnaireBuilder.Api.Api;

public readonly record struct Opt<T>(bool IsSet, T Value);

// Reads request fields with DRF serializer semantics: missing vs null vs blank,
// whitespace trimming, max length, and DRF's error messages keyed by field name.
// With partial = true (PATCH), missing required fields are not errors.
public sealed class Fields(JsonObject? body, bool partial = false)
{
    private readonly JsonObject _body = body ?? [];

    public Dictionary<string, List<string>> Errors { get; } = [];
    public bool IsValid => Errors.Count == 0;
    public IResult BadRequest() => Results.BadRequest(Errors);

    public void Add(string key, string message)
    {
        if (!Errors.TryGetValue(key, out var list)) Errors[key] = list = [];
        list.Add(message);
    }

    public Opt<string?> Char(string key, bool required = false, bool allowBlank = false,
        bool allowNull = false, int maxLength = 255)
    {
        if (!Present(key, required, out var node)) return default;
        if (node is null)
        {
            if (allowNull) return new(true, null);
            Add(key, "This field may not be null.");
            return default;
        }
        string text;
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String) text = v.GetValue<string>();
        else if (node is JsonValue n && n.GetValueKind() == JsonValueKind.Number) text = n.ToJsonString();
        else
        {
            Add(key, "Not a valid string.");
            return default;
        }
        text = text.Trim();
        if (text.Length == 0 && !allowBlank)
        {
            Add(key, "This field may not be blank.");
            return default;
        }
        if (text.Length > maxLength)
        {
            Add(key, $"Ensure this field has no more than {maxLength} characters.");
            return default;
        }
        return new(true, text);
    }

    // DRF JSONField: any JSON value except null. Returns the JSON text.
    public Opt<string> Json(string key, bool required = false)
    {
        if (!Present(key, required, out var node)) return default;
        if (node is null)
        {
            Add(key, "This field may not be null.");
            return default;
        }
        return new(true, node.ToJsonString());
    }

    public Opt<Guid> Uuid(string key, bool required = false)
    {
        if (!Present(key, required, out var node)) return default;
        if (node is null)
        {
            Add(key, "This field may not be null.");
            return default;
        }
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String &&
            Guid.TryParse(v.GetValue<string>(), out var id))
        {
            return new(true, id);
        }
        Add(key, "Must be a valid UUID.");
        return default;
    }

    private bool Present(string key, bool required, out JsonNode? node)
    {
        if (_body.TryGetPropertyValue(key, out node)) return true;
        if (required && !partial) Add(key, "This field is required.");
        return false;
    }
}

public static class ApiResults
{
    public static IResult NotFound(string model) =>
        Results.NotFound(new { detail = $"No {model} matches the given query." });

    public static IResult Created<T>(T body) => Results.Json(body, statusCode: StatusCodes.Status201Created);
}
