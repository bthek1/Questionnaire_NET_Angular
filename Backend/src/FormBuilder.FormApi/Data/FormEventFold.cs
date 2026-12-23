using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Data;

/// <summary>
/// The C# copy of <c>fold</c> in Frontend/forms/src/app/lib/respondent-commands.ts. Both are tested
/// against testdata/respondent-commands.json, so change them together.
/// </summary>
public static class FormEventFold
{
    public sealed record Step(JsonObject Data, int PageNo);

    /// <summary>The state after each respondent command, in the order given.</summary>
    public static List<Step> Fold(IEnumerable<CommandLogEntry> events)
    {
        var bySeq = new Dictionary<int, Step>();
        var steps = new List<Step>();
        var cur = new Step([], 0);
        foreach (var e in events)
        {
            var payload = JsonNode.Parse(e.PayloadJson ?? "{}") as JsonObject ?? [];
            switch (e.Command)
            {
                case "StartForm":
                    cur = new Step(payload["data"]?.DeepClone() as JsonObject ?? [], (int?)payload["pageNo"] ?? 0);
                    break;
                case "ChangeAnswer":
                    var data = (JsonObject)cur.Data.DeepClone();
                    var name = (string?)payload["name"] ?? "";
                    var value = payload["value"];
                    if (IsEmpty(value)) data.Remove(name);
                    else data[name] = value!.DeepClone();
                    cur = cur with { Data = data };
                    break;
                case "ChangePage":
                    cur = cur with { PageNo = (int?)payload["pageNo"] ?? cur.PageNo };
                    break;
                case "JumpTo":
                    // A jump to an unknown or later seq keeps the state, like the frontend.
                    if ((int?)payload["toSeq"] is { } to && bySeq.TryGetValue(to, out var target)) cur = target;
                    break;
                // CompleteForm, OpenForm and CloseForm keep the state.
            }
            bySeq[e.Seq!.Value] = cur;
            steps.Add(cur);
        }
        return steps;
    }

    // SurveyJS drops empty answers from its data, so the fold does too.
    public static bool IsEmpty(JsonNode? value) => value switch
    {
        null => true,
        JsonArray a => a.Count == 0,
        JsonObject o => o.Count == 0,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length == 0,
        _ => false,
    };

    /// <summary>The first answer name whose value differs, or null when they match.</summary>
    public static string? FirstDifference(JsonObject expected, JsonObject actual) =>
        expected.Select(p => p.Key).Union(actual.Select(p => p.Key)).Order(StringComparer.Ordinal)
            .FirstOrDefault(k => !JsonNode.DeepEquals(expected[k], actual[k]));
}

/// <summary>
/// At submit, compares the stored log with the submitted answers. The result is a
/// reliability metric (`just events-report`); it never blocks a submit.
/// </summary>
public static class FormEventCheck
{
    public static async Task RecordAsync(TenantDbContext db, Guid formId, string answersJson, ILogger logger)
    {
        var events = await db.RespondentLog.AsNoTracking()
            .Where(x => x.EntityId == formId).OrderBy(x => x.Seq).ToListAsync();
        if (events.Count == 0) return;

        var folded = FormEventFold.Fold(events)[^1].Data;
        var answers = JsonNode.Parse(answersJson) as JsonObject ?? [];
        var difference = FormEventFold.FirstDifference(folded, answers);
        var gaps = events[^1].Seq!.Value + 1 - events.Count;

        await db.Forms.Where(x => x.Id == formId).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.EventsMatch, difference is null)
            .SetProperty(x => x.EventGaps, gaps));
        if (difference is not null)
            logger.LogWarning("Form {FormId}: the event log differs from the submitted answers at {Key} ({Gaps} missing seqs)",
                formId, difference, gaps);
    }
}
