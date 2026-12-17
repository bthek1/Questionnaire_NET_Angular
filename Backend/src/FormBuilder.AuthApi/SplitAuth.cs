using System.Data;
using Npgsql;

namespace FormBuilder.AuthApi;

// `dotnet run -- split-auth` (just net-split-auth): copies the users, their tenants and the keys from
// the catalog to the auth database, with their ids (issue #23, phase 2). It only reads the catalog and
// never changes a row that the auth database has, so it can run again. Then it compares each table
// on both sides; any difference is an error. Phase 5 removes it with the auth tables of the catalog.
public static class SplitAuth
{
    // In this order, for the foreign keys.
    public static readonly string[] Tables =
    [
        "tenants", "asp_net_users", "asp_net_user_claims", "asp_net_user_logins", "asp_net_user_tokens",
        "data_protection_keys", "processed_messages",
    ];

    public static async Task<int> RunAsync(string catalog, string auth, TextWriter output, CancellationToken ct = default)
    {
        await using var source = await OpenAsync(catalog, readOnly: true, ct);
        await using var target = await OpenAsync(auth, readOnly: false, ct);
        // One snapshot for the copy and the check: a write to the catalog during the run shows as a
        // difference instead of being half copied.
        await using var snapshot = await source.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);

        var columns = new Dictionary<string, string[]>();
        foreach (var table in Tables) columns[table] = await ColumnsAsync(target, table, ct);

        var copied = new Dictionary<string, int>();
        await using (var tx = await target.BeginTransactionAsync(ct))
        {
            foreach (var table in Tables) copied[table] = await CopyAsync(source, target, table, columns[table], ct);
            await tx.CommitAsync(ct);
        }

        output.WriteLine($"{"table",-22} {"catalog",8} {"auth",8} {"copied",7}  checksum");
        var differ = 0;
        foreach (var table in Tables)
        {
            var (rows, sum) = await SummaryAsync(source, table, columns[table], ct);
            var (authRows, authSum) = await SummaryAsync(target, table, columns[table], ct);
            var same = rows == authRows && sum == authSum;
            if (!same) differ++;
            output.WriteLine($"{table,-22} {rows,8} {authRows,8} {copied[table],7}  {(same ? $"{sum[..12]} same" : $"{sum[..12]} {authSum[..12]} DIFFERENT")}");
        }
        if (differ == 0)
        {
            output.WriteLine("0 differences.");
            return 0;
        }
        output.WriteLine($"{differ} of {Tables.Length} tables differ. The auth database has a row that the catalog does not, " +
            "or one that changed after it was copied. Nothing was overwritten.");
        return 1;
    }

    // The catalog of FormApi, which still holds the users from before the auth database. The only
    // place where AuthApi reads it; Phase 5 removes both.
    public static string CatalogConnectionString(IConfiguration config) =>
        Postgres.ConnectionString(config, "Default", config["DB_NAME"] ?? "form_builder_catalog");

    // True when the catalog has users and the auth database none: the copy has not run yet, and
    // nobody could sign in. A new installation has no catalog yet.
    public static async Task<bool> NotCopiedAsync(string catalog, string auth, CancellationToken ct = default)
    {
        await using var target = await OpenAsync(auth, readOnly: true, ct);
        if (await CountAsync(target, "asp_net_users", ct) > 0) return false;
        try
        {
            await using var source = await OpenAsync(catalog, readOnly: true, ct);
            return await CountAsync(source, "asp_net_users", ct) > 0;
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.InvalidCatalogName or PostgresErrorCodes.UndefinedTable)
        {
            return false;
        }
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString, bool readOnly, CancellationToken ct)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
        // The server refuses every write on this connection.
        if (readOnly) builder.Options = "-c default_transaction_read_only=on";
        var conn = new NpgsqlConnection(builder.ConnectionString);
        await conn.OpenAsync(ct);
        // Timestamps as text must look the same on both sides.
        await ExecuteAsync(conn, "SET TIME ZONE 'UTC'", ct);
        return conn;
    }

    // The columns of the auth database. The catalog table may have more, such as tenants.provisioned_at.
    private static async Task<string[]> ColumnsAsync(NpgsqlConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name = @t ORDER BY ordinal_position", conn);
        cmd.Parameters.AddWithValue("t", table);
        var names = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) names.Add(Quote(reader.GetString(0)));
        if (names.Count == 0) throw new InvalidOperationException($"The auth database has no table {table}. Migrate it first.");
        return [.. names];
    }

    // Streams the rows as COPY text into a temporary table, then adds the ones the auth database
    // lacks. A row with the id or the email of one it has is left out, and the check finds it.
    private static async Task<int> CopyAsync(NpgsqlConnection source, NpgsqlConnection target, string table, string[] columns, CancellationToken ct)
    {
        var list = string.Join(", ", columns);
        var incoming = $"incoming_{table}";
        await ExecuteAsync(target, $"CREATE TEMP TABLE {incoming} (LIKE {table}) ON COMMIT DROP", ct);
        using (var reader = await source.BeginTextExportAsync($"COPY (SELECT {list} FROM {table}) TO STDOUT", ct))
        await using (var writer = await target.BeginTextImportAsync($"COPY {incoming} ({list}) FROM STDIN", ct))
        {
            var buffer = new char[81920];
            int read;
            while ((read = await reader.ReadAsync(buffer, ct)) > 0) await writer.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        var added = await ExecuteAsync(target, $"INSERT INTO {table} ({list}) SELECT {list} FROM {incoming} ON CONFLICT DO NOTHING", ct);

        // Ids copied into an identity column leave its sequence behind, and the next insert would
        // take a copied id.
        await using var cmd = new NpgsqlCommand(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name = @t AND is_identity = 'YES'", target);
        cmd.Parameters.AddWithValue("t", table);
        var identities = new List<string>();
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) identities.Add(reader.GetString(0));
        foreach (var column in identities)
            await ExecuteAsync(target,
                $"SELECT setval(pg_get_serial_sequence('{table}', '{column}'), max({Quote(column)})) FROM {table} HAVING max({Quote(column)}) IS NOT NULL", ct);
        return added;
    }

    // The number of rows and an MD5 over all of them, in a fixed order.
    private static async Task<(long Rows, string Sum)> SummaryAsync(NpgsqlConnection conn, string table, string[] columns, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            $"SELECT count(*), md5(coalesce(string_agg(r, E'\\n' ORDER BY r), '')) FROM (SELECT ROW({string.Join(", ", columns)})::text AS r FROM {table}) rows", conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return (reader.GetInt64(0), reader.GetString(1));
    }

    private static async Task<long> CountAsync(NpgsqlConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"SELECT count(*) FROM {table}", conn);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static string Quote(string name) => $"\"{name.Replace("\"", "\"\"")}\"";
}
