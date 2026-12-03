using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuestionnaireBuilder.Api.Pdf;

public record MatrixRow(string Label, string? Selected);

public record ResolvedQuestion(
    string Name, string Title, string Type, string DisplayValue,
    IReadOnlyList<string> Columns, IReadOnlyList<MatrixRow> Rows)
{
    public bool IsMatrix => Type == "matrix";
}

// Port of Django questionnaires/pdf.py _resolve_questions: SurveyJS JSON plus
// answers to a flat list of questions with human-readable answers.
// Only top-level page elements are listed, as in the Django version.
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
            string? label = selected is null ? null : Lookup(columns, PyStr(selected));
            return new MatrixRow(row.Value, label);
        }).ToList();
        return new ResolvedQuestion(name, title, "matrix", "", columns.Select(c => c.Value).ToList(), resolvedRows);
    }

    private static string Display(JsonArray? choices, JsonNode? raw)
    {
        if (raw is null) return "";
        var labels = choices is { Count: > 0 } ? LabelMap(choices) : null;
        string Label(JsonNode? v) => labels is null ? PyStr(v) : Lookup(labels, PyStr(v));
        return raw is JsonArray list ? string.Join(", ", list.Select(Label)) : Label(raw);
    }

    // Insertion-ordered value -> label pairs; a repeated value keeps its first
    // position and takes the last label, like a Python dict.
    private static List<KeyValuePair<string, string>> LabelMap(JsonArray? choices)
    {
        var map = new List<KeyValuePair<string, string>>();
        foreach (var c in choices ?? [])
        {
            string key, label;
            if (c is JsonObject o)
            {
                key = o.TryGetPropertyValue("value", out var v) ? PyStr(v) : "";
                label = o.TryGetPropertyValue("text", out var t) ? Text(t) ?? PyStr(t) : key;
            }
            else
            {
                key = label = PyStr(c);
            }
            var index = map.FindIndex(p => p.Key == key);
            if (index >= 0) map[index] = new(key, label);
            else map.Add(new(key, label));
        }
        return map;
    }

    private static string Lookup(List<KeyValuePair<string, string>> map, string key) =>
        map.FirstOrDefault(p => p.Key == key) is { Key: not null } hit ? hit.Value : key;

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    // SurveyJS titles and choice texts may be localised objects: {"default": "...", "fr": "..."}.
    private static string? Text(JsonNode? node) => node switch
    {
        JsonValue => Str(node),
        JsonObject o => Str(o["default"]) ?? o.Select(p => Str(p.Value)).FirstOrDefault(s => s is not null),
        _ => null,
    };

    // Python str() of a JSON-decoded value, so labels match the Django output.
    public static string PyStr(JsonNode? node) => node switch
    {
        null => "None",
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            _ => v.ToJsonString(),
        },
        _ => PyRepr(node),
    };

    // Python repr() of a decoded list or dict, as str() prints containers.
    private static string PyRepr(JsonNode? node) => node switch
    {
        JsonArray a => "[" + string.Join(", ", a.Select(PyRepr)) + "]",
        JsonObject o => "{" + string.Join(", ", o.Select(p => $"{Quote(p.Key)}: {PyRepr(p.Value)}")) + "}",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => Quote(v.GetValue<string>()),
        _ => PyStr(node),
    };

    private static string Quote(string s) =>
        s.Contains('\'') && !s.Contains('"')
            ? "\"" + s.Replace("\\", "\\\\") + "\""
            : "'" + s.Replace("\\", "\\\\").Replace("'", "\\'") + "'";
}
