using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FormBuilder.Api.Data;

// `dotnet run -- split-tenants [source]` (just net-split-tenants): copies the one database to the
// catalog and a database for each tenant (issue #22). It only reads the source.
// Every target is one transaction, compared with the source before its commit. A target that has
// data is compared and never written, so it is safe to run again. The catalog goes last: until
// then the app finds no tenant, so it cannot use a half-copied one.
public static class TenantSplit
{
    private const string ApplicationName = "split-tenants";

    // From and Where say where the rows come from. Where gets the tenant as {0}.
    private sealed record Table(string Name, string? From = null, string Where = "true");

    // In the order of their foreign keys. Not outbox_messages: a published row has no reader any
    // more, and the copy does not start while one is unpublished.
    private static readonly Table[] TenantTables =
    [
        new("form_types", Where: "tenant_id = '{0}'"),
        new("battery_types", Where: "tenant_id = '{0}'"),
        new("batteries", Where: "battery_type_id IN (SELECT id FROM battery_types WHERE tenant_id = '{0}')"),
        new("forms", Where: "form_type_id IN (SELECT id FROM form_types WHERE tenant_id = '{0}')"),
        new("form_events", Where: "form_id IN (SELECT f.id FROM forms f JOIN form_types t ON t.id = f.form_type_id WHERE t.tenant_id = '{0}')"),
    ];

    private static readonly Table[] CatalogTables =
    [
        new("tenants"),
        new("asp_net_users"),
        new("asp_net_user_claims"),
        new("asp_net_user_logins"),
        new("asp_net_user_tokens"),
        new("data_protection_keys"),
        new("processed_messages"),
        new("old_share_links", From: $"""
            (SELECT f.share_token AS token, t.tenant_id, '{OldShareLink.Form}' AS kind FROM forms f JOIN form_types t ON t.id = f.form_type_id
             UNION ALL
             SELECT b.share_token, t.tenant_id, '{OldShareLink.Battery}' FROM batteries b JOIN battery_types t ON t.id = b.battery_type_id) links
            """),
    ];

    public static async Task<int> RunAsync(IServiceProvider services, string? sourceName, TextWriter output, CancellationToken ct = default)
    {
        var config = services.GetRequiredService<IConfiguration>();
        if (!Database.IsSplit(config))
        {
            output.WriteLine($"Run this with {Database.SplitDatabases} on: it copies to the databases that the setting uses.");
            return 1;
        }
        var catalog = Unpooled(Database.ConnectionString(config));
        var from = new NpgsqlConnectionStringBuilder(catalog) { Database = sourceName ?? Database.OneName }.ConnectionString;

        await using var source = new NpgsqlConnection(from);
        try
        {
            await source.OpenAsync(ct);
        }
        catch (PostgresException e)
        {
            output.WriteLine($"Cannot read the source: {e.MessageText}");
            return 1;
        }
        // One snapshot for all tenants, and the server refuses a write.
        await using var snapshot = await source.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await ExecuteAsync(source, "SET TRANSACTION READ ONLY", ct);

        if (await ProblemsAsync(source, catalog, ct) is { Count: > 0 } problems)
        {
            foreach (var problem in problems) output.WriteLine(problem);
            output.WriteLine("Nothing was copied.");
            return 1;
        }

        output.WriteLine($"{"Database",-40}{"Table",-22}{"Source",10}{"Target",10}  Result");
        var failed = 0;
        foreach (var tenant in await ColumnAsync<Guid>(source, "SELECT id FROM tenants ORDER BY created_at, id", ct))
            await TryAsync(Database.TenantName(tenant), async () =>
            {
                await using var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>()
                    .UseNpgsql(Unpooled(Database.TenantConnectionString(config, tenant))).Options);
                await db.Database.MigrateAsync(ct);
                return await CopyAsync(source, (NpgsqlConnection)db.Database.GetDbConnection(), TenantTables, tenant, output, ct);
            });
        if (failed == 0)
            await TryAsync("catalog", async () =>
            {
                await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(catalog).Options);
                await db.Database.MigrateAsync(ct);
                return await CopyAsync(source, (NpgsqlConnection)db.Database.GetDbConnection(), CatalogTables, null, output, ct);
            });
        else output.WriteLine("The catalog was not copied, so no tenant can be used yet. Run the command again after a fix.");

        output.WriteLine(failed == 0 ? "0 differences." : $"{failed} databases failed.");
        return failed == 0 ? 0 : 1;

        async Task TryAsync(string name, Func<Task<bool>> copy)
        {
            try
            {
                if (await copy()) return;
                output.WriteLine($"{name} has other data than the source, and was not changed. If that data is not needed, drop the database and run the command again.");
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
            {
                output.WriteLine($"{name} FAILED: {e.Message}");
            }
            failed++;
        }
    }

    // The app would start with no users, and an account made then would stop the copy. Only for the
    // default names: a benchmark or a test has its own catalog beside the dev database.
    public static async Task<bool> IsWaitingAsync(IConfiguration config, CancellationToken ct)
    {
        var catalog = new NpgsqlConnectionStringBuilder(Unpooled(Database.ConnectionString(config)));
        if (catalog.Database != Database.CatalogName) return false;
        catalog.Database = Database.OneName;
        await using var source = new NpgsqlConnection(catalog.ConnectionString);
        try
        {
            await source.OpenAsync(ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            return false;
        }
        return await ScalarAsync<bool>(source, "SELECT to_regclass('tenants') IS NOT NULL", ct)
            && await ScalarAsync<bool>(source, "SELECT EXISTS (SELECT 1 FROM tenants)", ct);
    }

    // What would lose rows or leave some behind, each with its fix.
    private static async Task<List<string>> ProblemsAsync(NpgsqlConnection source, string catalog, CancellationToken ct)
    {
        var name = source.Database;
        if (name == new NpgsqlConnectionStringBuilder(catalog).Database) return [$"{name} is both the source and the catalog. Set DB_NAME to another name for the catalog, or leave it out."];

        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(new NpgsqlConnectionStringBuilder(catalog) { Database = name }.ConnectionString).Options);
        if ((await db.Database.GetPendingMigrationsAsync(ct)).Any())
            return [$"{name} is not on the latest schema. Run `Tenancy__SplitDatabases=false just net-migrate`."];

        var problems = new List<string>();
        var open = await ScalarAsync<long>(source, $"""
            SELECT count(*) FROM pg_stat_activity
            WHERE datname = current_database() AND backend_type = 'client backend' AND application_name <> '{ApplicationName}'
            """, ct);
        if (open > 0) problems.Add($"{name} has {open} other open connections. Stop the API and every other client: what they write after the copy would be lost.");
        if (await Database.OwnerlessReportAsync(db, ct) is { } ownerless) problems.Add($"{ownerless} Do that with Tenancy__SplitDatabases=false.");
        var unpublished = await ScalarAsync<long>(source, "SELECT count(*) FROM outbox_messages WHERE published_at IS NULL", ct);
        if (unpublished > 0) problems.Add($"{unpublished} outbox messages are not published. Run the API with RABBITMQ_URL until `just mq-report` shows 0 unpublished.");
        var mixed = await ScalarAsync<long>(source, """
            SELECT count(*) FROM forms f JOIN form_types t ON t.id = f.form_type_id
            JOIN batteries b ON b.id = f.battery_id JOIN battery_types bt ON bt.id = b.battery_type_id
            WHERE bt.tenant_id <> t.tenant_id
            """, ct);
        if (mixed > 0) problems.Add($"{mixed} forms are in a battery of another tenant, so no database can hold both. Delete those batteries first.");
        return problems;
    }

    // False when the target has other data than the source.
    private static async Task<bool> CopyAsync(
        NpgsqlConnection source, NpgsqlConnection target, Table[] tables, Guid? tenant, TextWriter output, CancellationToken ct)
    {
        if (target.State != ConnectionState.Open) await target.OpenAsync(ct);
        await using var tx = await target.BeginTransactionAsync(ct);
        // An API that ran on the empty catalog made a key. Without a user it protects nothing.
        if (tenant is null && await ScalarAsync<long>(target, "SELECT count(*) FROM tenants", ct) == 0)
            await ExecuteAsync(target, "DELETE FROM data_protection_keys; DELETE FROM processed_messages", ct);

        var isEmpty = true;
        foreach (var table in tables)
            isEmpty &= await ScalarAsync<long>(target, $"SELECT count(*) FROM {table.Name}", ct) == 0;

        var same = true;
        foreach (var table in tables)
        {
            // provisioned_at is set below: it says that this copy is ready.
            var columns = string.Join(", ", await ColumnAsync<string>(target, $"""
                SELECT column_name::text FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name = '{table.Name}' AND column_name <> 'provisioned_at' ORDER BY ordinal_position
                """, ct));
            var rows = $"{table.From ?? table.Name} WHERE {string.Format(table.Where, tenant)}";
            if (isEmpty)
            {
                await using var reader = await source.BeginRawBinaryCopyAsync($"COPY (SELECT {columns} FROM {rows}) TO STDOUT (FORMAT BINARY)", ct);
                await using var writer = await target.BeginRawBinaryCopyAsync($"COPY {table.Name} ({columns}) FROM STDIN (FORMAT BINARY)", ct);
                await reader.CopyToAsync(writer, ct);
            }
            var (expected, actual) = (await FingerprintAsync(source, columns, rows, ct), await FingerprintAsync(target, columns, table.Name, ct));
            same &= expected == actual;
            output.WriteLine($"{(tenant is { } id ? Database.TenantName(id) : "catalog"),-40}{table.Name,-22}{expected.Rows,10}{actual.Rows,10}  " +
                (expected != actual ? "DIFFERENT" : isEmpty ? "copied, same checksum" : "was there, same checksum"));
        }
        if (!same) return false;
        if (!isEmpty) return true;

        foreach (var table in tables)
            foreach (var column in await ColumnAsync<string>(target, $"SELECT column_name::text FROM information_schema.columns WHERE table_schema = 'public' AND table_name = '{table.Name}' AND is_identity = 'YES'", ct))
                await ExecuteAsync(target, $"SELECT setval(pg_get_serial_sequence('{table.Name}', '{column}'), coalesce(max({column}), 1), max({column}) IS NOT NULL) FROM {table.Name}", ct);
        if (tenant is null) await ExecuteAsync(target, "UPDATE tenants SET provisioned_at = now()", ct);
        await tx.CommitAsync(ct);
        return true;
    }

    // Named columns, because a table that got columns later has them in another order.
    private static async Task<(long Rows, string Checksum)> FingerprintAsync(NpgsqlConnection conn, string columns, string rows, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"""
            SELECT count(*), coalesce(md5(string_agg(hash, '' ORDER BY hash COLLATE "C")), '')
            FROM (SELECT md5(ROW({columns})::text) AS hash FROM {rows}) hashes
            """, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return (reader.GetInt64(0), reader.GetString(1));
    }

    private static string Unpooled(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, CommandTimeout = 0, ApplicationName = ApplicationName }.ConnectionString;

    private static async Task ExecuteAsync(NpgsqlConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection conn, string sql, CancellationToken ct) => (await ColumnAsync<T>(conn, sql, ct))[0];

    private static async Task<List<T>> ColumnAsync<T>(NpgsqlConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var values = new List<T>();
        while (await reader.ReadAsync(ct)) values.Add(reader.GetFieldValue<T>(0));
        return values;
    }
}
