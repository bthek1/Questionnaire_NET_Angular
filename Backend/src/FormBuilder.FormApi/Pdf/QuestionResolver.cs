using System.Text.Json;
using System.Text.Json.Nodes;

namespace FormBuilder.FormApi.Pdf;

public record MatrixRow(string Label, string? Selected);

public record ResolvedQuestion(
    string Name, string Title, string Type, string DisplayValue,
    IReadOnlyList<string> Columns, IReadOnlyList<MatrixRow> Rows)
{
    public bool IsMatrix => Type == "matrix";
}

// SurveyJS JSON plus answers to a flat list of questions with readable answers.
// Only top-level page elements are listed; panels and dynamic panels are not expanded.
public static class QuestionResolver
{
    public static List<ResolvedQuestion> Resolve(JsonNode? survey, JsonNode? answers)
    {
        var answerMap = answers as JsonObject ?? [];
        var result = new List<ResolvedQuestion>();
        if ((survey as JsonObject)?["pages"] is not JsonArray pages) return result;

        foreach (var page in pages)
        {
            if ((page as JsonObject)?["elements"] is not JsonArray elements) continue;
            foreach (var element in elements.OfType<JsonObject>())
            {
                var name = Str(element["name"]) ?? "";
                var title = Text(element["title"]) is { Length: > 0 } t ? t : name;
                var type = Str(element["type"]) ?? "";
                answerMap.TryGetPropertyValue(name, out var raw);

                result.Add(type == "matrix"
                    ? ResolveMatrix(element, name, title, raw)
                    : new ResolvedQuestion(name, title, type, Display(element["choices"] as JsonArray, raw), [], []));
            }
        }
        return result;
    }

    private static ResolvedQuestion ResolveMatrix(JsonObject element, string name, string title, JsonNode? raw)
    {
        var columns = LabelMap(element["columns"] as JsonArray);
        var rows = LabelMap(element["rows"] as JsonArray);
        var rowAnswers = raw as JsonObject ?? [];
        var resolvedRows = rows.Select(row =>
        {
            rowAnswers.TryGetPropertyValue(row.Key, out var selected);
            string? label = selected is null ? null : Lookup(columns, Key(selected));
            return new MatrixRow(row.Value, label);
        }).ToList();
        return new ResolvedQuestion(name, title, "matrix", "", columns.Select(c => c.Value).ToList(), resolvedRows);
    }

    private static string Display(JsonArray? choices, JsonNode? raw)
    {
        if (raw is null) return "";
        var labels = choices is { Count: > 0 } ? LabelMap(choices) : null;
        string Label(JsonNode? v) => labels is null ? Format(v) : Lookup(labels, Key(v), Format(v));
        return raw is JsonArray list ? string.Join(", ", list.Select(Label)) : Label(raw);
    }

    // Value -> label pairs in choice order. A repeated value keeps its first
    // position and takes the last label.
    private static List<KeyValuePair<string, string>> LabelMap(JsonArray? choices)
    {
        var map = new List<KeyValuePair<string, string>>();
        foreach (var c in choices ?? [])
        {
            string key, label;
            if (c is JsonObject o)
            {
                key = o.TryGetPropertyValue("value", out var v) ? Key(v) : "";
                label = o.TryGetPropertyValue("text", out var t) ? Text(t) ?? Format(t) : Format(v);
            }
            else
            {
                key = Key(c);
                label = Format(c);
            }
            var index = map.FindIndex(p => p.Key == key);
            if (index >= 0) map[index] = new(key, label);
            else map.Add(new(key, label));
        }
        return map;
    }

    private static string Lookup(List<KeyValuePair<string, string>> map, string key, string? fallback = null) =>
        map.FirstOrDefault(p => p.Key == key) is { Key: not null } hit ? hit.Value : fallback ?? key;

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    // SurveyJS titles and choice texts may be localised objects: {"default": "...", "fr": "..."}.
    private static string? Text(JsonNode? node) => node switch
    {
        JsonValue => Str(node),
        JsonObject o => Str(o["default"]) ?? o.Select(p => Str(p.Value)).FirstOrDefault(s => s is not null),
        _ => null,
    };

    // Matches an answer to a choice value. SurveyJS may store 2 for a choice
    // declared as "2", so scalars compare by their text.
    private static string Key(JsonNode? node) => node switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => node.ToJsonString(),
    };

    // Answer text for people: Yes/No, no quotes, lists joined, objects as pairs.
    public static string Format(JsonNode? node) => node switch
    {
        null => "",
        JsonValue v => v.GetValueKind() switch
        {
            // A signature. Its text is the encoded picture, thousands of characters long.
            JsonValueKind.String when v.GetValue<string>().StartsWith("data:", StringComparison.Ordinal) => "(picture)",
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.True => "Yes",
            JsonValueKind.False => "No",
            _ => v.ToJsonString(),
        },
        JsonArray a => string.Join(", ", a.Select(Format).Where(s => s.Length > 0)),
        // A file answer: the name, not the content.
        JsonObject o when Str(o["name"]) is { } name && Str(o["content"]) is not null => name,
        JsonObject o => string.Join("; ", o.Select(p => $"{p.Key}: {Format(p.Value)}")),
        _ => node.ToJsonString(),
    };
}
