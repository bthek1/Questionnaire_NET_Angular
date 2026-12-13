using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace FormBuilder.Api.Data;

// Settings (configuration keys):
//   Tenancy:SplitDatabases   true: a catalog database, and a database for each tenant on the same
//                            server. The database user needs CREATEDB. Default: one database for
//                            everything. Temporary, see issue #22.
public static class Database
{
    public const string SplitDatabases = "Tenancy:SplitDatabases";

    public const string CatalogName = "form_builder_catalog";
    public const string OneName = "questionnaire_db";

    public static bool IsSplit(IConfiguration config) => config.GetValue<bool>(SplitDatabases);

    // The only place that makes this name. It comes from the id, never from text that a user typed.
    public static string TenantName(Guid tenant) => $"tenant_{tenant:N}";

    // Each tenant has its own pool in each API instance, and the server allows 100 connections.
    public static string TenantConnectionString(IConfiguration config, Guid tenant) =>
        new NpgsqlConnectionStringBuilder(ConnectionString(config))
        {
            Database = TenantName(tenant),
            MaxPoolSize = 5,
            ConnectionIdleLifetime = 10,
        }.ConnectionString;

    // For background work on every tenant. Without a pool, so a sweep leaves no connection open in
    // each database, and with short limits, so one that does not answer soon gives way to the next.
    public static string BackgroundConnectionString(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, Timeout = 5, CommandTimeout = 5 }.ConnectionString;

    // The catalog when split, else the one database. Local defaults match docker-compose.yml, so
    // the API finds the dev database without extra setup.
    public static string ConnectionString(IConfiguration config) =>
        config.GetConnectionString("Default") ?? new NpgsqlConnectionStringBuilder
        {
            Host = config["DB_HOST"] ?? "localhost",
            Port = int.Parse(config["DB_PORT"] ?? "5432"),
            Database = config["DB_NAME"] ?? (IsSplit(config) ? CatalogName : OneName),
            Username = config["DB_USER"] ?? "questionnaire_user",
            Password = config["DB_PASSWORD"] ?? "questionnaire_pass",
        }.ConnectionString;

    // Rows from before accounts existed. Nobody sees them until create-user claims them.
    public static async Task<string?> OwnerlessReportAsync(AppDbContext db, CancellationToken ct = default)
    {
        var types = await db.FormTypes.CountAsync(x => x.TenantId == null, ct);
        var batteryTypes = await db.BatteryTypes.CountAsync(x => x.TenantId == null, ct);
        return types + batteryTypes == 0
            ? null
            : $"{types} form types and {batteryTypes} battery types have no owner, so nobody can see them. " +
              "Run `just net-create-user <email>` to create a user who owns them.";
    }

    public static async Task MigrateAsync(AppDbContext db, CancellationToken ct = default)
    {
        await SnakeCaseHistoryColumnsAsync(db, ct);
        await db.Database.MigrateAsync(ct);
    }

    // The databases to visit for work on every tenant. While there is only one, it is visited once,
    // and the tenant of the scope has no effect.
    public static async Task<List<Guid>> TenantIdsAsync(IServiceScopeFactory scopes, IConfiguration config, CancellationToken ct)
    {
        if (!IsSplit(config)) return [Guid.Empty];
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Tenants
            .Where(x => x.ProvisionedAt != null).Select(x => x.Id).ToListAsync(ct);
    }

    // The catalog, then every tenant, one line each. A tenant that fails does not stop the others.
    // False when any failed.
    public static async Task<bool> MigrateSplitAsync(IServiceProvider services, TextWriter output, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        output.WriteLine($"catalog: {await ApplyAsync(catalog, ct)}");

        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var tenants = await catalog.Tenants.OrderBy(x => x.CreatedAt).Select(x => new { x.Id, x.ProvisionedAt }).ToListAsync(ct);
        if (tenants.Count == 0 && await TenantSplit.IsWaitingAsync(services.GetRequiredService<IConfiguration>(), ct))
        {
            output.WriteLine($"The data is still in {OneName}. Run `just net-split-tenants` to copy it, or drop that database to start empty.");
            return false;
        }
        var failed = 0;
        foreach (var tenant in tenants)
        {
            string result;
            try
            {
                result = tenant.ProvisionedAt is null
                    ? await ProvisionAsync(services, tenant.Id, ct)
                    : await MigrateTenantAsync(scopes, tenant.Id, ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                failed++;
                result = $"FAILED: {e.Message}";
            }
            output.WriteLine($"{TenantName(tenant.Id)}: {result}");
        }
        if (failed > 0) output.WriteLine($"{failed} of {tenants.Count} tenant databases failed.");
        return failed == 0;
    }

    private static async Task<string> ProvisionAsync(IServiceProvider services, Guid tenant, CancellationToken ct)
    {
        await services.GetRequiredService<TenantProvisioner>().ProvisionAsync(tenant, ct);
        return "created";
    }

    private static async Task<string> MigrateTenantAsync(IServiceScopeFactory scopes, Guid tenant, CancellationToken ct)
    {
        await using var scope = scopes.CreateTenantScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
        // Without a pool: the command visits every tenant, and each pool would keep a connection open.
        db.Database.SetConnectionString(new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()) { Pooling = false }.ConnectionString);
        // EF would create it, and an empty database would hide that the data is gone.
        if (!await db.GetService<IRelationalDatabaseCreator>().ExistsAsync(ct))
            throw new InvalidOperationException("The database does not exist. Restore it from a backup.");
        return await ApplyAsync(db, ct);
    }

    private static async Task<string> ApplyAsync(DbContext db, CancellationToken ct)
    {
        // Asked of the history table, which a new database does not have.
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).Count();
        if (pending == 0) return "up to date";
        await db.Database.MigrateAsync(ct);
        return $"{pending} migration{(pending == 1 ? "" : "s")} applied";
    }

    // UseSnakeCaseNamingConvention also applies to EF's history table, so EF reads
    // migration_id and product_version. Databases migrated before the convention
    // still have MigrationId and ProductVersion; rename them once.
    private static Task SnakeCaseHistoryColumnsAsync(AppDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM information_schema.columns
                           WHERE table_schema = current_schema()
                             AND table_name = '__EFMigrationsHistory' AND column_name = 'MigrationId') THEN
                    ALTER TABLE "__EFMigrationsHistory" RENAME COLUMN "MigrationId" TO migration_id;
                    ALTER TABLE "__EFMigrationsHistory" RENAME COLUMN "ProductVersion" TO product_version;
                END IF;
            END $$;
            """, ct);
}
