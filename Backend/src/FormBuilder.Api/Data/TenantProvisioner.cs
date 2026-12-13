using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Api.Data;

// Creates and migrates the database of each tenant that has none, and tries again after a failure.
// Idle while Tenancy:SplitDatabases is off. Only this class and the migrate and split-tenants commands may call
// MigrateAsync: it creates a missing database, so a request must never do it.
public sealed class TenantProvisioner(
    IServiceScopeFactory scopes, IConfiguration config, TimeProvider time, ILogger<TenantProvisioner> log) : BackgroundService
{
    // Also finds the tenants of an instance that stopped halfway.
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _wake = new(0);
    // A database that is ready stays ready, so only a new tenant costs a query per request.
    private readonly ConcurrentDictionary<Guid, bool> _ready = new();
    private readonly HashSet<Guid> _warned = [];

    // Call it after a user was created. It saves the wait for the next look.
    public void Wake()
    {
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    public async Task<bool> IsReadyAsync(Guid tenant, CatalogDbContext catalog, CancellationToken ct)
    {
        if (!Database.IsSplit(config) || _ready.ContainsKey(tenant)) return true;
        if (!await catalog.Tenants.AnyAsync(x => x.Id == tenant && x.ProvisionedAt != null, ct)) return false;
        return _ready[tenant] = true;
    }

    // Safe to repeat and to run from several instances at once. Returns when the database is ready.
    public async Task ProvisionAsync(Guid tenant, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateTenantScope(tenant);
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        // The lock ends with the transaction. The database is created on another connection,
        // because CREATE DATABASE cannot run in a transaction.
        await using var tx = await catalog.Database.BeginTransactionAsync(ct);
        await catalog.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({tenant.ToString()}, 0))", ct);
        // Read after the lock: another instance may have done it while this one waited.
        if (!await catalog.Tenants.AnyAsync(x => x.Id == tenant && x.ProvisionedAt == null, ct)) return;

        await scope.ServiceProvider.GetRequiredService<TenantDbContext>().Database.MigrateAsync(ct);
        var now = time.GetUtcNowMicros();
        await catalog.Tenants.Where(x => x.Id == tenant).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProvisionedAt, now), ct);
        await tx.CommitAsync(ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (!Database.IsSplit(config)) return;
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await ProvisionNewAsync(stopping);
            }
            catch (Exception e) when (!stopping.IsCancellationRequested)
            {
                // The catalog itself cannot be read.
                log.LogWarning("Could not look for new tenants: {Reason}", e.Message);
            }
            await _wake.WaitAsync(RetryInterval, stopping);
        }
    }

    private async Task ProvisionNewAsync(CancellationToken ct)
    {
        List<Guid> tenants;
        await using (var scope = scopes.CreateAsyncScope())
            tenants = await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Tenants
                .Where(x => x.ProvisionedAt == null).OrderBy(x => x.CreatedAt).Select(x => x.Id).ToListAsync(ct);
        foreach (var tenant in tenants)
        {
            var started = time.GetTimestamp();
            try
            {
                await ProvisionAsync(tenant, ct);
                log.LogInformation("Created {Database} in {Milliseconds:F0} ms.", Database.TenantName(tenant), time.GetElapsedTime(started).TotalMilliseconds);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                // Once per tenant, because it tries again every few seconds.
                if (_warned.Add(tenant))
                    log.LogWarning(e, "Could not create {Database}. Trying again every {Seconds} s.", Database.TenantName(tenant), RetryInterval.TotalSeconds);
            }
        }
    }
}
