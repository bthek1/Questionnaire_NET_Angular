using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace FormBuilder.Api.Data;

// The catalog database, and a database for each tenant on the same server. The database user needs
// CREATEDB.
public static class Database
{
    public const string CatalogName = "form_builder_catalog";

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

    // The catalog.
    public static string ConnectionString(IConfiguration config) =>
        Postgres.ConnectionString(config, "Default", config["DB_NAME"] ?? CatalogName);

    // The databases to visit for work on every tenant.
    public static async Task<List<Guid>> TenantIdsAsync(IServiceScopeFactory scopes, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<RegistryDbContext>().Tenants
            .Where(x => x.ProvisionedAt != null).Select(x => x.Id).ToListAsync(ct);
    }

    // The catalog, then every tenant, one line each. A tenant that fails does not stop the others.
    // False when any failed.
    public static async Task<bool> MigrateAsync(IServiceProvider services, TextWriter output, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        output.WriteLine($"catalog: {await ApplyAsync(scope.ServiceProvider.GetRequiredService<CatalogDbContext>(), ct)}");
        var catalog = scope.ServiceProvider.GetRequiredService<RegistryDbContext>();

        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var tenants = await catalog.Tenants.OrderBy(x => x.CreatedAt).Select(x => new { x.Id, x.ProvisionedAt }).ToListAsync(ct);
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
}
