using System.Text.Json;

namespace FormBuilder.Api.Json;

public static class ApiJson
{
    public static void Configure(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    }

    // AddValidation() keys errors by the C# member name ("Title"). Use the JSON
    // name the client sent ("title"), like the errors the handlers add.
    public static void CamelCaseErrorKeys(ProblemDetailsContext context)
    {
        if (context.ProblemDetails is not HttpValidationProblemDetails problem) return;
        var errors = problem.Errors.ToDictionary(e => JsonNamingPolicy.CamelCase.ConvertName(e.Key), e => e.Value);
        problem.Errors.Clear();
        foreach (var (key, messages) in errors) problem.Errors[key] = messages;
    }

    public static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
