using System.Text.Json.Nodes;
using FormBuilder.Mobile.Core.Bridge;
using Microsoft.Data.Sqlite;

namespace FormBuilder.Mobile.Core.Offline;

// A form that was completed on this phone. Body: what PATCH .../submit takes, or null when others
// changed the form first, and the person has to complete it again. Through: the server has every
// command up to this one, as far as this phone knows.
public sealed record SavedSubmit(string? Body, int Through, string? Problem)
{
    // Nothing is left to do for the person.
    public bool IsWaiting => Body is not null && Problem is null;
    public bool NeedsReview => Body is null;
}

// An answer that the server refused, for the person to read before they delete it.
public sealed record KeptAnswer(string Question, string Value);

public sealed partial class OfflineStore
{
    private const string Submits = """
        CREATE TABLE submits (
            server TEXT NOT NULL, tenant TEXT NOT NULL, token TEXT NOT NULL, body TEXT, through INTEGER NOT NULL, at TEXT NOT NULL,
            PRIMARY KEY (server, token)) WITHOUT ROWID;
        -- The names of forms that were opened, for those that are not among the saved ones.
        CREATE TABLE names (
            server TEXT NOT NULL, token TEXT NOT NULL, name TEXT NOT NULL, title TEXT NOT NULL,
            PRIMARY KEY (server, token)) WITHOUT ROWID;
        """;

    public const string ReviewText = "Other people changed this form after you completed it. Check the answers and complete it again.";

    public Task<SavedSubmit?> SubmitAsync(Uri server, ShareLink link) => RunAsync(db =>
    {
        using var read = Command(db, "SELECT s.body, s.through, p.text FROM submits s LEFT JOIN problems p ON p.server = s.server AND p.token = s.token WHERE s.server = $server AND s.token = $token", server, link);
        using var rows = read.ExecuteReader();
        return rows.Read() ? new SavedSubmit(Text(rows, 0), rows.GetInt32(1), Text(rows, 2)) : null;
    }, null);

    public Task SetNameAsync(Uri server, ShareLink link, string name, string title) => RunAsync(db =>
    {
        using var write = Command(db, "INSERT OR REPLACE INTO names VALUES ($server, $token, $name, $title)", server, link);
        write.Parameters.AddWithValue("$name", name);
        write.Parameters.AddWithValue("$title", title);
        write.ExecuteNonQuery();
        return true;
    }, false);

    // False when it could not be saved: then it exists only on the screen.
    public Task<bool> SaveSubmitAsync(Uri server, ShareLink link, string body, int through) =>
        ChangeSubmitAsync(server, link, """
            INSERT OR REPLACE INTO submits VALUES ($server, $tenant, $token, $body, $through, $at);
            DELETE FROM problems WHERE server = $server AND token = $token;
            """, ("$tenant", link.Tenant.ToString()), ("$body", body), ("$through", through), ("$at", DateTimeOffset.UtcNow.ToString("O")));

    public Task<bool> SetReviewAsync(Uri server, ShareLink link) =>
        ChangeSubmitAsync(server, link, "UPDATE submits SET body = NULL WHERE server = $server AND token = $token");

    public Task<bool> SetThroughAsync(Uri server, ShareLink link, int through) =>
        ChangeSubmitAsync(server, link, "UPDATE submits SET through = $through WHERE server = $server AND token = $token", ("$through", through));

    // The person does not need these answers any more. The form itself stays.
    public Task<bool> DiscardAsync(Uri server, ShareLink link) =>
        ChangeSubmitAsync(server, link, """
            DELETE FROM submits WHERE server = $server AND token = $token;
            DELETE FROM unsent_commands WHERE server = $server AND token = $token;
            DELETE FROM problems WHERE server = $server AND token = $token;
            """);

    private async Task<bool> ChangeSubmitAsync(Uri server, ShareLink link, string sql, params (string Name, object Value)[] values)
    {
        var isDone = await RunAsync(db =>
        {
            using var transaction = db.BeginTransaction();
            using var change = Command(db, sql, server, link);
            foreach (var (name, value) in values) change.Parameters.AddWithValue(name, value);
            change.ExecuteNonQuery();
            transaction.Commit();
            return true;
        }, false).ConfigureAwait(false);
        UnsentChanged?.Invoke();
        return isDone;
    }

    // The answers of this phone that the server does not have: all of a completed form, else those
    // that changed.
    public async Task<List<KeptAnswer>> KeptAnswersAsync(Uri server, ShareLink link)
    {
        var titles = new Dictionary<string, string>();
        var answers = new Dictionary<string, JsonNode?>();
        foreach (var command in await UnsentAsync(server, link).ConfigureAwait(false))
        {
            if (command.Command != "ChangeAnswer" || command.Payload["name"]?.GetValue<string>() is not { } name) continue;
            if (command.Payload["title"] is JsonValue title && title.TryGetValue<string>(out var text) && text.Length > 0) titles[name] = text;
            if (command.Payload["derived"] is null) answers[name] = command.Payload["value"];
        }
        if ((await SubmitAsync(server, link).ConfigureAwait(false))?.Body is { } body && JsonNode.Parse(body)?["answers"] is JsonObject all)
            answers = all.ToDictionary(a => a.Key, a => a.Value);
        return [.. answers.Select(a => new KeptAnswer(titles.GetValueOrDefault(a.Key, a.Key), Written(a.Value)))];
    }

    private static string Written(JsonNode? value) => value switch
    {
        null => "(empty)",
        JsonArray list => string.Join(", ", list.Select(Written)),
        // A file: its name, not its content.
        JsonObject file when file["content"] is not null && file["name"] is { } name => name.ToString(),
        JsonObject parts => string.Join(", ", parts.Select(p => $"{p.Key}: {Written(p.Value)}")),
        JsonValue flag when flag.TryGetValue<bool>(out var yes) => yes ? "Yes" : "No",
        // A signature is a picture as text.
        _ => value.ToString() is var text && text.StartsWith("data:", StringComparison.Ordinal) ? "(picture)" : text,
    };
}
