using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Session;
using Microsoft.Data.Sqlite;

namespace FormBuilder.Mobile.Core.Offline;

// A form with work that the server does not have. Problem: why the person has to look at it, null
// while it only waits. The names are null when the form was never here with the server in reach.
public sealed record UnsentForm(ShareLink Link, int Count, string? Problem, string? Name = null, string? TypeTitle = null, bool IsCompleted = false, bool NeedsReview = false);

// What this phone keeps for when the server is out of reach: an encrypted SQLite file, whose key
// is in the secret store. Rows belong to a server address, like the cookies.
// Without the file the app still works online. So nothing here throws: a failure sets Failed, and
// reads then return nothing.
public sealed partial class OfflineStore(string path, ISecretStore secrets, Action<string>? log = null) : ObservableObject, IDisposable
{
    internal const string KeyName = "offline-key";

    // One step per schema version, in order. Never change one that was released: add the next.
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE unsent_commands (
            server TEXT NOT NULL, tenant TEXT NOT NULL, token TEXT NOT NULL, seq INTEGER NOT NULL,
            at TEXT NOT NULL, command TEXT NOT NULL, payload TEXT NOT NULL,
            PRIMARY KEY (server, token, seq)) WITHOUT ROWID;
        CREATE TABLE problems (
            server TEXT NOT NULL, token TEXT NOT NULL, text TEXT NOT NULL,
            PRIMARY KEY (server, token)) WITHOUT ROWID;
        """,
        SavedForms,
        Submits,
    ];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private SqliteConnection? _db;

    // The last read or write did not work, so answers may exist only on the screen.
    [ObservableProperty]
    public partial bool Failed { get; private set; }

    // On any thread, after a change of what the server does not have yet.
    public event Action? UnsentChanged;

    public long Size => new[] { path, path + "-wal" }.Where(File.Exists).Sum(f => new FileInfo(f).Length);

    // The unsent commands of a form, in order.
    public Task<List<StoredCommand>> UnsentAsync(Uri server, ShareLink link) => RunAsync(db =>
    {
        using var read = Command(db, "SELECT seq, at, command, payload FROM unsent_commands WHERE server = $server AND token = $token ORDER BY seq", server, link);
        using var rows = read.ExecuteReader();
        var found = new List<StoredCommand>();
        while (rows.Read())
            found.Add(new(rows.GetInt32(0), rows.GetString(1), rows.GetString(2), System.Text.Json.Nodes.JsonNode.Parse(rows.GetString(3))!.AsObject()));
        return found;
    }, []);

    // Forgets the commands up to `through`, which the server has, and saves `commands`: next to the
    // others, or in place of them when a merge gave them new seqs.
    public async Task SaveAsync(Uri server, ShareLink link, int through, IReadOnlyList<StoredCommand> commands, bool replace = false)
    {
        await SaveOnlyAsync(server, link, through, commands, replace).ConfigureAwait(false);
        UnsentChanged?.Invoke();
    }

    private Task SaveOnlyAsync(Uri server, ShareLink link, int through, IReadOnlyList<StoredCommand> commands, bool replace) => RunAsync(db =>
    {
        using var transaction = db.BeginTransaction();
        // A merge gives new seqs, and what the server had of the old ones came with its log.
        if (!replace) MoveToStored(db, server, link, through);
        using (var forget = Command(db, "DELETE FROM unsent_commands WHERE server = $server AND token = $token AND ($all OR seq <= $through)", server, link))
        {
            forget.Parameters.AddWithValue("$all", replace);
            forget.Parameters.AddWithValue("$through", through);
            forget.ExecuteNonQuery();
        }
        foreach (var c in commands)
        {
            using var add = Command(db, "INSERT OR REPLACE INTO unsent_commands VALUES ($server, $tenant, $token, $seq, $at, $command, $payload)", server, link);
            add.Parameters.AddWithValue("$tenant", link.Tenant.ToString());
            add.Parameters.AddWithValue("$seq", c.Seq);
            add.Parameters.AddWithValue("$at", c.At);
            add.Parameters.AddWithValue("$command", c.Command);
            add.Parameters.AddWithValue("$payload", c.Payload.ToJsonString());
            add.ExecuteNonQuery();
        }
        // Nothing waits any more, so there is nothing left to refuse.
        using (var solved = Command(db, "DELETE FROM problems WHERE server = $server AND token = $token AND NOT EXISTS (SELECT 1 FROM unsent_commands u WHERE u.server = $server AND u.token = $token) AND NOT EXISTS (SELECT 1 FROM submits s WHERE s.server = $server AND s.token = $token AND s.body IS NOT NULL)", server, link))
            solved.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }, false);

    // After the submit: the server has every answer, and nobody can open the form any more.
    public async Task ForgetAsync(Uri server, ShareLink link)
    {
        await SaveAsync(server, link, int.MaxValue, [], replace: true).ConfigureAwait(false);
        await RunAsync(db =>
        {
            Remove(db, server, link.Token);
            using var submit = Command(db, "DELETE FROM submits WHERE server = $server AND token = $token; DELETE FROM problems WHERE server = $server AND token = $token", server, link);
            submit.ExecuteNonQuery();
            return true;
        }, false).ConfigureAwait(false);
        UnsentChanged?.Invoke();
    }

    public async Task SetProblemAsync(Uri server, ShareLink link, string? text)
    {
        await RunAsync(db =>
        {
            using var write = Command(db, text is null
                ? "DELETE FROM problems WHERE server = $server AND token = $token"
                : "INSERT OR REPLACE INTO problems VALUES ($server, $token, $text)", server, link);
            if (text is not null) write.Parameters.AddWithValue("$text", text);
            write.ExecuteNonQuery();
            return true;
        }, false).ConfigureAwait(false);
        UnsentChanged?.Invoke();
    }

    // Those that only wait come first: a refused photo must not hold up the answers of other forms.
    public Task<List<UnsentForm>> UnsentFormsAsync(Uri server) => RunAsync(db =>
    {
        using var read = db.CreateCommand();
        read.CommandText = """
            SELECT w.tenant, w.token, sum(w.commands), p.text, coalesce(f.name, n.name), coalesce(t.title, n.title), s.body IS NOT NULL, s.token IS NOT NULL AND s.body IS NULL FROM (
                SELECT tenant, token, 1 AS commands, at FROM unsent_commands WHERE server = $server
                UNION ALL SELECT tenant, token, 0, at FROM submits WHERE server = $server) w
            LEFT JOIN submits s ON s.server = $server AND s.token = w.token
            LEFT JOIN problems p ON p.server = $server AND p.token = w.token
            LEFT JOIN forms f ON f.server = $server AND f.token = w.token
            LEFT JOIN types t ON t.server = $server AND t.id = f.type_id
            LEFT JOIN names n ON n.server = $server AND n.token = w.token
            GROUP BY w.tenant, w.token ORDER BY p.text IS NOT NULL, min(w.at)
            """;
        read.Parameters.AddWithValue("$server", server.ToString());
        using var rows = read.ExecuteReader();
        var found = new List<UnsentForm>();
        while (rows.Read())
        {
            var needsReview = rows.GetBoolean(7);
            found.Add(new(new(Guid.Parse(rows.GetString(0)), Guid.Parse(rows.GetString(1))), rows.GetInt32(2), Text(rows, 3) ?? (needsReview ? ReviewText : null),
                Text(rows, 4), Text(rows, 5), rows.GetBoolean(6), needsReview));
        }
        return found;
    }, []);

    private static string? Text(SqliteDataReader rows, int column) => rows.IsDBNull(column) ? null : rows.GetString(column);

    // For tests: SQLite then answers as on a full disk.
    internal Task LimitPagesAsync(int pages) => RunAsync(db =>
    {
        Execute(db, $"PRAGMA max_page_count = {pages}");
        return true;
    }, false);

    private static SqliteCommand Command(SqliteConnection db, string sql, Uri server, ShareLink link)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$server", server.ToString());
        command.Parameters.AddWithValue("$token", link.Token.ToString());
        return command;
    }

    // One at a time and off the caller's thread: SQLite blocks, and the first call opens the file.
    private async Task<T> RunAsync<T>(Func<SqliteConnection, T> work, T fallback)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var result = await Task.Run(async () => work(_db ??= await OpenAsync().ConfigureAwait(false))).ConfigureAwait(false);
            Failed = false;
            return result;
        }
        // Every error, because the secret store throws the platform's own ones.
        catch (Exception e)
        {
            log?.Invoke($"Offline store: {e.Message}");
            Failed = true;
            return fallback;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        SQLitePCL.Batteries_V2.Init();
        var key = await secrets.GetAsync(KeyName).ConfigureAwait(false);
        if (key is null)
        {
            key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            await secrets.SetAsync(KeyName, key).ConfigureAwait(false);
        }
        try
        {
            return Open(key);
        }
        // SQLITE_NOTADB: another key wrote the file, so nobody can read it any more. Kept aside
        // instead of deleted, in case that is wrong.
        catch (SqliteException e) when (e.SqliteErrorCode == 26)
        {
            log?.Invoke("Offline store: the key does not open the file; starting a new one");
            foreach (var end in new[] { "-wal", "-shm" }) File.Delete(path + end);
            File.Move(path, path + ".unreadable", overwrite: true);
            return Open(key);
        }
    }

    private SqliteConnection Open(string key)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Password = key, Pooling = false }.ToString());
        try
        {
            db.Open();
            // FULL: a saved answer survives a phone that loses power, not only an app that is killed.
            Execute(db, "PRAGMA journal_mode = WAL; PRAGMA synchronous = FULL;");
            for (var version = Version(db); version < Migrations.Length; version++)
            {
                using var transaction = db.BeginTransaction();
                Execute(db, Migrations[version] + $"PRAGMA user_version = {version + 1};");
                transaction.Commit();
            }
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static int Version(SqliteConnection db)
    {
        using var read = db.CreateCommand();
        read.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(read.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void Execute(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        _db?.Dispose();
        _db = null;
    }
}
