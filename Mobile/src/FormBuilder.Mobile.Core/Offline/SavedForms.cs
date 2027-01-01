using System.Text.Json;
using System.Text.Json.Nodes;
using FormBuilder.Mobile.Core.Bridge;
using Microsoft.Data.Sqlite;

namespace FormBuilder.Mobile.Core.Offline;

// The answers of GET /api/public/offline and POST /api/public/offline/content. The times stay text:
// a version is only compared, and the survey page reads the rest.
public sealed record OfflineManifest(List<ManifestType> Types, List<ManifestForm> Forms, List<Guid> UnreadTenants);
public sealed record ManifestType(Guid Id, Guid TenantId, string Title, string Version);
public sealed record ManifestForm(Guid Token, Guid TenantId, Guid FormTypeId, string Name, string CreatedAt, string? StartedAt, int? Seq);
public sealed record OfflineContent(List<ContentType> Types, List<ContentForm> Forms, List<Guid> Later, List<Guid> UnreadTenants);
public sealed record ContentType(Guid Id, string Version, JsonElement FormJson);
public sealed record ContentForm(Guid Token, List<JsonElement> Commands, bool Complete);

public sealed record TypeRef(Guid Tenant, Guid Id);
// After: the newest command that the phone has, null for none.
public sealed record FormRef(Guid Tenant, Guid Token, int? After);
public sealed record Missing(List<TypeRef> Types, List<FormRef> Forms);

public sealed record SavedForm(ShareLink Link, string Name, string TypeTitle, bool IsStarted);
public sealed record SavedQuery(Guid? Tenant = null, string Search = "", string Status = "", string Sort = "");
public sealed record SavedPage(List<SavedForm> Forms, int Total);

// The open public forms, for when the server is out of reach. A log here is always the first part
// of the server's log without a gap, so it is a true older state of the form, and what is recorded
// on top of it merges like that of any phone that was offline.
public sealed partial class OfflineStore
{
    private const string SavedForms = """
        CREATE TABLE types (
            server TEXT NOT NULL, id TEXT NOT NULL, title TEXT NOT NULL, version TEXT, json TEXT,
            PRIMARY KEY (server, id)) WITHOUT ROWID;
        -- position: the order of the manifest, newest first. loaded: its log was here in full once.
        CREATE TABLE forms (
            server TEXT NOT NULL, token TEXT NOT NULL, tenant TEXT NOT NULL, type_id TEXT NOT NULL, name TEXT NOT NULL,
            created_at TEXT NOT NULL, started_at TEXT, position INTEGER NOT NULL, loaded INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (server, token)) WITHOUT ROWID;
        CREATE TABLE stored_commands (
            server TEXT NOT NULL, token TEXT NOT NULL, seq INTEGER NOT NULL, json TEXT NOT NULL,
            PRIMARY KEY (server, token, seq)) WITHOUT ROWID;
        CREATE TABLE syncs (server TEXT NOT NULL PRIMARY KEY, tag TEXT, at TEXT NOT NULL) WITHOUT ROWID;
        """;

    // When this phone last had everything, and the ETag of that manifest. Null before the first time.
    public Task<(string Tag, DateTimeOffset At)?> LastSyncAsync(Uri server) => RunAsync<(string, DateTimeOffset)?>(db =>
    {
        using var read = Sql(db, "SELECT tag, at FROM syncs WHERE server = $server", server);
        using var rows = read.ExecuteReader();
        return rows.Read() ? (rows.GetString(0), DateTimeOffset.Parse(rows.GetString(1), System.Globalization.CultureInfo.InvariantCulture)) : null;
    }, null);

    public Task SetLastSyncAsync(Uri server, string tag, DateTimeOffset at) => RunAsync(db =>
    {
        using var write = Sql(db, "INSERT OR REPLACE INTO syncs VALUES ($server, $tag, $at)", server, ("$tag", tag), ("$at", at.ToString("O")));
        write.ExecuteNonQuery();
        return true;
    }, false);

    // Takes over the list of the server, and returns what is missing or old. A form that left the
    // list goes, unless its tenant could not be read or this phone still has answers to send.
    // Null when the store does not work.
    public Task<Missing?> UseManifestAsync(Uri server, OfflineManifest manifest) => RunAsync<Missing?>(db =>
    {
        using var transaction = db.BeginTransaction();
        var missing = new Missing([], []);
        using (var saved = Sql(db, """
            INSERT INTO types (server, id, title) VALUES ($server, $id, $title)
            ON CONFLICT DO UPDATE SET title = excluded.title RETURNING version
            """, server, ("$id", null), ("$title", null)))
            foreach (var type in manifest.Types)
            {
                saved.Parameters["$id"].Value = type.Id.ToString();
                saved.Parameters["$title"].Value = type.Title;
                if (saved.ExecuteScalar() as string != type.Version) missing.Types.Add(new(type.TenantId, type.Id));
            }

        using (var saved = Sql(db, """
            INSERT INTO forms (server, token, tenant, type_id, name, created_at, started_at, position, loaded)
            VALUES ($server, $token, $tenant, $type, $name, $created, $started, $position, $seq < 0)
            ON CONFLICT DO UPDATE SET type_id = excluded.type_id, name = excluded.name, started_at = excluded.started_at, position = excluded.position,
                loaded = loaded OR $seq <= coalesce((SELECT max(seq) FROM stored_commands c WHERE c.server = $server AND c.token = $token), -1)
            RETURNING coalesce((SELECT max(seq) FROM stored_commands c WHERE c.server = $server AND c.token = $token), -1)
            """, server, ("$token", null), ("$tenant", null), ("$type", null), ("$name", null), ("$created", null), ("$started", null), ("$position", null), ("$seq", null)))
            foreach (var (position, form) in manifest.Forms.Index())
            {
                saved.Parameters["$token"].Value = form.Token.ToString();
                saved.Parameters["$tenant"].Value = form.TenantId.ToString();
                saved.Parameters["$type"].Value = form.FormTypeId.ToString();
                saved.Parameters["$name"].Value = form.Name;
                saved.Parameters["$created"].Value = form.CreatedAt;
                saved.Parameters["$started"].Value = (object?)form.StartedAt ?? DBNull.Value;
                saved.Parameters["$position"].Value = position;
                saved.Parameters["$seq"].Value = form.Seq ?? -1;
                var has = Convert.ToInt32(saved.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
                if (has < (form.Seq ?? -1)) missing.Forms.Add(new(form.TenantId, form.Token, has < 0 ? null : has));
            }

        var listed = manifest.Forms.Select(f => f.Token).ToHashSet();
        var unread = manifest.UnreadTenants.ToHashSet();
        var gone = new List<Guid>();
        using (var read = Sql(db, """
            SELECT token, tenant FROM forms f WHERE server = $server
            AND NOT EXISTS (SELECT 1 FROM unsent_commands u WHERE u.server = f.server AND u.token = f.token)
            AND NOT EXISTS (SELECT 1 FROM submits s WHERE s.server = f.server AND s.token = f.token)
            """, server))
        using (var rows = read.ExecuteReader())
            while (rows.Read())
                if (Guid.Parse(rows.GetString(0)) is var token && !listed.Contains(token) && !unread.Contains(Guid.Parse(rows.GetString(1)))) gone.Add(token);
        foreach (var token in gone) Remove(db, server, token);
        using (var unused = Sql(db, "DELETE FROM types WHERE server = $server AND NOT EXISTS (SELECT 1 FROM forms f WHERE f.server = types.server AND f.type_id = types.id)", server))
            unused.ExecuteNonQuery();
        using (var old = Sql(db, """
            DELETE FROM names WHERE server = $server
            AND NOT EXISTS (SELECT 1 FROM unsent_commands u WHERE u.server = names.server AND u.token = names.token)
            AND NOT EXISTS (SELECT 1 FROM submits s WHERE s.server = names.server AND s.token = names.token)
            """, server))
            old.ExecuteNonQuery();
        transaction.Commit();
        return missing;
    }, null);

    public Task<bool> SaveContentAsync(Uri server, OfflineContent content) => RunAsync(db =>
    {
        using var transaction = db.BeginTransaction();
        foreach (var type in content.Types)
        {
            using var save = Sql(db, "UPDATE types SET version = $version, json = $json WHERE server = $server AND id = $id", server,
                ("$version", type.Version), ("$json", type.FormJson.GetRawText()), ("$id", type.Id.ToString()));
            save.ExecuteNonQuery();
        }
        foreach (var form in content.Forms)
            Append(db, server, form.Token, -1, form.Commands.Select(c => (c.GetProperty("seq").GetInt32(), c.GetRawText())), form.Complete);
        transaction.Commit();
        return true;
    }, false);

    // What an open form loaded from the server: every command after `after`, -1 for all of them.
    public Task AddStoredAsync(Uri server, ShareLink link, string commands, int after) => RunAsync(db =>
    {
        using var all = JsonDocument.Parse(commands);
        using var transaction = db.BeginTransaction();
        Append(db, server, link.Token, after, all.RootElement.EnumerateArray().Select(c => (c.GetProperty("seq").GetInt32(), c.GetRawText())), complete: after < 0);
        transaction.Commit();
        return true;
    }, false);

    // `commands` is everything after `after`. When that is more than this phone has, some are missing
    // in between, and all wait for the next sync. A log of the server can have gaps of its own.
    // Only forms of the manifest are kept: not the private ones that a signed-in person opens.
    private static void Append(SqliteConnection db, Uri server, Guid token, int after, IEnumerable<(int Seq, string Json)> commands, bool complete)
    {
        using var read = Sql(db, """
            SELECT coalesce((SELECT max(seq) FROM stored_commands WHERE server = $server AND token = $token), -1)
            FROM forms WHERE server = $server AND token = $token
            """, server, ("$token", token.ToString()));
        if (read.ExecuteScalar() is not long last || after > last) return;
        foreach (var (seq, json) in commands)
        {
            if (seq <= last) continue;
            using var add = Sql(db, "INSERT INTO stored_commands VALUES ($server, $token, $seq, $json)", server, ("$token", token.ToString()), ("$seq", seq), ("$json", json));
            add.ExecuteNonQuery();
        }
        if (!complete) return;
        using var loaded = Sql(db, "UPDATE forms SET loaded = 1 WHERE server = $server AND token = $token", server, ("$token", token.ToString()));
        loaded.ExecuteNonQuery();
    }

    // The server has these commands of this phone now. Without them, the form would open with older
    // answers the next time the server is out of reach.
    private static void MoveToStored(SqliteConnection db, Uri server, ShareLink link, int through)
    {
        var confirmed = new List<(int Seq, string Json)>();
        using (var read = Sql(db, "SELECT seq, at, command, payload FROM unsent_commands WHERE server = $server AND token = $token AND seq <= $through ORDER BY seq",
            server, ("$token", link.Token.ToString()), ("$through", through)))
        using (var rows = read.ExecuteReader())
            while (rows.Read())
                confirmed.Add((rows.GetInt32(0), new JsonObject
                {
                    ["seq"] = rows.GetInt32(0), ["command"] = rows.GetString(2), ["at"] = rows.GetString(1),
                    ["payload"] = JsonNode.Parse(rows.GetString(3)), ["visitor"] = null, ["mine"] = true,
                }.ToJsonString()));
        if (confirmed.Count > 0) Append(db, server, link.Token, confirmed[0].Seq - 1, confirmed, complete: false);
    }

    private static void Remove(SqliteConnection db, Uri server, Guid token)
    {
        using var remove = Sql(db, """
            DELETE FROM stored_commands WHERE server = $server AND token = $token;
            DELETE FROM forms WHERE server = $server AND token = $token;
            """, server, ("$token", token.ToString()));
        remove.ExecuteNonQuery();
    }

    // As GET .../by-token/{token} answers for an open form, or null. The survey page reads the
    // answers from the log, never from here.
    public Task<string?> SavedFormAsync(Uri server, ShareLink link) => RunAsync(db =>
    {
        using var read = Sql(db, $"SELECT f.name, f.created_at, f.started_at, t.id, t.title, t.version, t.json {OpenForms} AND f.token = $token", server, ("$token", link.Token.ToString()));
        using var rows = read.ExecuteReader();
        if (!rows.Read()) return null;
        var (created, version) = (rows.GetString(1), rows.GetString(5));
        return new JsonObject
        {
            ["id"] = Guid.Empty.ToString(), ["formTypeId"] = rows.GetString(3), ["tenantId"] = link.Tenant.ToString(), ["shareToken"] = link.Token.ToString(),
            ["name"] = rows.GetString(0), ["answers"] = new JsonObject(), ["metrics"] = new JsonObject(), ["surveyJsonSnapshot"] = new JsonObject(),
            ["createdAt"] = created, ["updatedAt"] = created, ["startedAt"] = rows.IsDBNull(2) ? null : rows.GetString(2), ["submittedAt"] = null,
            ["formType"] = new JsonObject
            {
                ["id"] = rows.GetString(3), ["title"] = rows.GetString(4), ["formJson"] = JsonNode.Parse(rows.GetString(6)),
                ["isPublic"] = true, ["createdAt"] = version, ["updatedAt"] = version,
            },
        }.ToJsonString();
    }, null);

    // As GET .../commands answers, or null when the form is not on this phone.
    public Task<string?> SavedCommandsAsync(Uri server, ShareLink link) => RunAsync(db =>
    {
        using var read = Sql(db, $"""
            SELECT (SELECT '[' || coalesce(group_concat(json, ',' ORDER BY seq), '') || ']' FROM stored_commands c WHERE c.server = f.server AND c.token = f.token)
            {OpenForms} AND f.token = $token
            """, server, ("$token", link.Token.ToString()));
        return read.ExecuteScalar() as string;
    }, null);

    public Task<bool> HasFormAsync(Uri server, ShareLink link) => RunAsync(db =>
    {
        using var read = Sql(db, $"SELECT 1 {OpenForms} AND f.token = $token", server, ("$token", link.Token.ToString()));
        return read.ExecuteScalar() is not null;
    }, false);

    // The forms that open without the server.
    private const string OpenForms = "FROM forms f JOIN types t ON t.server = f.server AND t.id = f.type_id WHERE f.server = $server AND f.loaded AND t.json IS NOT NULL";

    // A page of the list, with the filters and orders of GET /api/public/forms.
    public Task<SavedPage> SavedFormsAsync(Uri server, SavedQuery query, int page, int pageSize) => RunAsync(db =>
    {
        // Answers that wait here have started the form, whatever the server knows.
        const string started = "(f.started_at IS NOT NULL OR EXISTS (SELECT 1 FROM unsent_commands u WHERE u.server = f.server AND u.token = f.token) OR EXISTS (SELECT 1 FROM submits s WHERE s.server = f.server AND s.token = f.token))";
        var order = query.Sort switch
        {
            "createdAt" => "f.position DESC",
            "name" => "f.name COLLATE NOCASE, f.position",
            "typeTitle" => "t.title COLLATE NOCASE, f.position",
            _ => "f.position",
        };
        var status = query.Status switch
        {
            "" => "",
            "pending" => $" AND NOT {started}",
            "in_progress" => $" AND {started}",
            // The phone keeps no submitted forms.
            _ => " AND 0",
        };
        var text = query.Search.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
        using var read = Sql(db, $"""
            SELECT f.tenant, f.token, f.name, t.title, {started}, count(*) OVER () {OpenForms}{status}
            AND ($tenant IS NULL OR f.tenant = $tenant) AND (f.name LIKE $search ESCAPE '\' OR t.title LIKE $search ESCAPE '\')
            ORDER BY {order} LIMIT $size OFFSET $skip
            """, server, ("$tenant", query.Tenant?.ToString()), ("$search", $"%{text}%"), ("$size", pageSize), ("$skip", (page - 1) * pageSize));
        using var rows = read.ExecuteReader();
        var (found, total) = (new List<SavedForm>(), 0);
        while (rows.Read())
        {
            found.Add(new(new(Guid.Parse(rows.GetString(0)), Guid.Parse(rows.GetString(1))), rows.GetString(2), rows.GetString(3), rows.GetBoolean(4)));
            total = rows.GetInt32(5);
        }
        return new SavedPage(found, total);
    }, new([], 0));

    private static SqliteCommand Sql(SqliteConnection db, string sql, Uri server, params (string Name, object? Value)[] values)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$server", server.ToString());
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }
}
