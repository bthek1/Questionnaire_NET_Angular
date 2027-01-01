using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FormBuilder.Mobile.Core.Offline;

// One respondent command as the API takes it: { seq, at, command, payload }. The commands are in
// Frontend/forms/src/app/lib/respondent-commands.ts.
public sealed record StoredCommand(int Seq, string At, string Command, JsonObject Payload)
{
    // Throws a FormatException for anything that is not a command.
    public static StoredCommand From(JsonNode? node)
    {
        try
        {
            if (node is JsonObject o && o["seq"] is { } seq && o["at"] is { } at && o["command"] is { } command)
                return new(seq.GetValue<int>(), at.GetValue<string>(), command.GetValue<string>(), o["payload"]?.DeepClone() as JsonObject ?? []);
        }
        catch (InvalidOperationException)
        {
        }
        throw new FormatException("Not a respondent command.");
    }

    public static List<StoredCommand> ListFrom(string json)
    {
        try
        {
            return JsonNode.Parse(json) is JsonArray all ? [.. all.Select(From)] : throw new FormatException("Not a list of commands.");
        }
        catch (JsonException e)
        {
            throw new FormatException("Not a list of commands.", e);
        }
    }

    public JsonObject ToJson() => new() { ["seq"] = Seq, ["at"] = At, ["command"] = Command, ["payload"] = Payload.DeepClone() };

    // The same command, whatever its seq. The server may write the time with fewer digits, and
    // jsonb changes the order of the keys.
    public string Key => $"{Command} {DateTimeOffset.Parse(At, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUnixTimeMilliseconds()} {Canonical(Payload)}";

    private static string Canonical(JsonNode? value) => value switch
    {
        null => "null",
        JsonObject o => $"{{{string.Join(',', o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{JsonSerializer.Serialize(p.Key)}:{Canonical(p.Value)}"))}}}",
        JsonArray a => $"[{string.Join(',', a.Select(Canonical))}]",
        // 1 and 1.0 are the same number to the survey page.
        _ when value.GetValueKind() == JsonValueKind.Number => double.Parse(value.ToJsonString(), CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture),
        _ when value.GetValueKind() == JsonValueKind.String => JsonSerializer.Serialize(value.GetValue<string>()),
        _ => value.ToJsonString(),
    };
}
