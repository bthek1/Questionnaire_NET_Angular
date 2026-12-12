using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FormBuilder.Api.Json;

public static class ApiJson
{
    public static void Configure(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        // The Web defaults read numbers from strings, which makes every int an
        // integer|string union in the OpenAPI document. No client sends that.
        o.NumberHandling = JsonNumberHandling.Strict;
    }

    // A JsonElement has no shape, so the document would give it an empty schema
    // (unknown in TypeScript). Every JsonElement the API exposes is a JSON object.
    // A bare object schema allows any properties; openapi-typescript maps it to
    // Record<string, unknown> with --empty-objects-unknown.
    public static Task DescribeJsonElement(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken _)
    {
        var type = context.JsonTypeInfo.Type;
        if (type == typeof(JsonElement) || type == typeof(JsonElement?))
        {
            schema.Type = type == typeof(JsonElement) ? JsonSchemaType.Object : JsonSchemaType.Object | JsonSchemaType.Null;
        }
        return Task.CompletedTask;
    }

    // An [AsParameters] property is documented as "PageSize". Binding ignores case, but the
    // generated types should use the same names as the bodies.
    public static Task CamelCaseQueryNames(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken _)
    {
        foreach (var p in (operation.Parameters ?? []).OfType<OpenApiParameter>().Where(p => p.In == ParameterLocation.Query))
            p.Name = JsonNamingPolicy.CamelCase.ConvertName(p.Name!);
        return Task.CompletedTask;
    }

    // AddValidation() keys errors by the C# member name ("Title"). Use the JSON
    // name the client sent ("title"), like the errors the handlers add.
    public static void CamelCaseErrorKeys(ProblemDetailsContext context)
    {
        if (context.ProblemDetails is not HttpValidationProblemDetails problem) return;
        // Each segment of a nested key: "Events[0].Seq" becomes "events[0].seq", like the body.
        var errors = problem.Errors.ToDictionary(
            e => string.Join('.', e.Key.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)),
            e => e.Value);
        problem.Errors.Clear();
        foreach (var (key, messages) in errors) problem.Errors[key] = messages;
    }

    public static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
