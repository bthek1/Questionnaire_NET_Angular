using Npgsql;

namespace FormBuilder.AuthApi;

// Until issue #23, phase 2, the users lived in FormApi's catalog. `just net-split-auth` copied them to
// the auth database, and phase 5 drops them from the catalog. An installation that never ran the copy
// would lose its users at that drop, so `migrate` stops first (see Cli).
public static class OldCatalogUsers
{
    public static string CatalogConnectionString(IConfiguration config) =>
        Postgres.ConnectionString(config, "Default", config["DB_NAME"] ?? "form_builder_catalog");

    // True when the catalog has users and the auth database none. A new installation has no catalog,
    // and a migrated one has no users table there.
    public static async Task<bool> NotCopiedAsync(string catalog, string auth, CancellationToken ct = default)
    {
        await using var target = await OpenAsync(auth, ct);
        if (await CountUsersAsync(target, ct) > 0) return false;
        try
        {
            await using var source = await OpenAsync(catalog, ct);
            return await CountUsersAsync(source, ct) > 0;
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.InvalidCatalogName or PostgresErrorCodes.UndefinedTable)
        {
            return false;
        }
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString, CancellationToken ct)
    {
        // The server refuses every write on this connection.
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, Options = "-c default_transaction_read_only=on" };
        var conn = new NpgsqlConnection(builder.ConnectionString);
        await conn.OpenAsync(ct);
        return conn;
    }

    private static async Task<long> CountUsersAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM asp_net_users", conn);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
