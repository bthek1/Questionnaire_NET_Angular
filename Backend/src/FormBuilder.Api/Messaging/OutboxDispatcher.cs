using System.Text;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Messaging;

// Publishes the rows of outbox_messages, and marks each batch once the broker has confirmed it.
// A crash in between publishes a row again, so consumers must accept a message twice.
// A submit wakes it for that tenant. A sweep over all tenants finds the rest.
// Settings (configuration keys):
//   Outbox:SweepSeconds   time between two sweeps. Default 60.
public sealed class OutboxDispatcher(
    string url, Outbox outbox, IServiceScopeFactory scopes, IConfiguration config, TimeProvider time, ILogger<OutboxDispatcher> log)
    : RabbitMqService(url, log)
{
    public static readonly TimeSpan KeepPublished = TimeSpan.FromDays(7);

    private const int BatchSize = 50;
    private static readonly TimeSpan CleanUpInterval = TimeSpan.FromHours(1);

    private readonly TimeSpan _sweepInterval = TimeSpan.FromSeconds(config.GetValue("Outbox:SweepSeconds", 60.0));
    private readonly HashSet<string> _failing = [];
    private DateTimeOffset _nextCleanUp;

    // With tracking, BasicPublishAsync returns when the broker has the message, and throws if not.
    protected override CreateChannelOptions ChannelOptions { get; } =
        new(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);

    protected override async Task RunAsync(IChannel channel, CancellationToken lost)
    {
        await Topology.DeclareOwnerEmailAsync(channel, OwnerEmailWorker.RetryDelay(config), lost);
        Ready();
        // Empty, so it starts with a sweep: for rows that an instance left behind when it stopped,
        // and for those that waited while the broker was away.
        var sweep = new Queue<Guid>();
        var (nextSweep, cleanUp) = (DateTimeOffset.MinValue, false);
        while (true)
        {
            // Between two tenants of a sweep too, so a long one does not hold up a new submit.
            if (outbox.TryTake(out var woken))
                await TryAsync(Name(woken), () => PublishAsync(channel, woken, false, lost), lost);
            else if (sweep.TryDequeue(out var tenant))
                await TryAsync(Name(tenant), () => PublishAsync(channel, tenant, cleanUp, lost), lost);
            else if (time.GetUtcNow() is var now && now < nextSweep)
                await outbox.WaitAsync(nextSweep - now, lost);
            else
            {
                (nextSweep, cleanUp) = (now + _sweepInterval, now >= _nextCleanUp);
                await TryAsync("the catalog", async () =>
                {
                    sweep = new(await Database.TenantIdsAsync(scopes, config, lost));
                    if (cleanUp) await CleanUpCatalogAsync(lost);
                }, lost);
            }
        }
    }

    private string Name(Guid tenant) => Database.IsSplit(config) ? Database.TenantName(tenant) : "the database";

    // A database that fails waits for the next sweep, and the others go on. A broker that fails ends
    // RunAsync, which starts again with a sweep.
    private async Task TryAsync(string database, Func<Task> act, CancellationToken lost)
    {
        try
        {
            await act();
            if (_failing.Remove(database)) log.LogInformation("The outbox of {Database} works again.", database);
        }
        catch (Exception e) when (e is not RabbitMQClientException && !lost.IsCancellationRequested)
        {
            // Once per outage, because each sweep tries again.
            if (_failing.Add(database))
                log.LogWarning(e, "Could not read the outbox of {Database}. Trying again every {Seconds} s.", database, _sweepInterval.TotalSeconds);
        }
    }

    private async Task PublishAsync(IChannel channel, Guid tenant, bool cleanUp, CancellationToken ct)
    {
        await using var scope = scopes.CreateTenantScope(tenant);
        var db = scope.GetBackgroundDb();
        while (await PublishBatchAsync(channel, db, ct) == BatchSize) { }
        if (!cleanUp) return;
        var before = time.GetUtcNow().UtcDateTime - KeepPublished;
        await db.OutboxMessages.Where(x => x.PublishedAt < before).ExecuteDeleteAsync(ct);
    }

    private async Task<int> PublishBatchAsync(IChannel channel, TenantDbContext db, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // SKIP LOCKED: another instance takes other rows instead of waiting for these.
        var batch = await db.OutboxMessages.FromSql($"""
            SELECT * FROM outbox_messages WHERE published_at IS NULL
            ORDER BY created_at LIMIT {BatchSize} FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        foreach (var message in batch)
        {
            var properties = new BasicProperties { MessageId = message.Id.ToString(), Persistent = true, ContentType = "application/json" };
            // mandatory: fails when the queue is gone, so the row stays and is tried again.
            await channel.BasicPublishAsync(Topology.Exchange, message.Type, mandatory: true, properties,
                Encoding.UTF8.GetBytes(message.PayloadJson), ct);
            message.PublishedAt = time.GetUtcNowMicros();
        }
        // Not `ct`: the broker has the messages, so a cancelled commit would only repeat them.
        await db.SaveChangesAsync(CancellationToken.None);
        await tx.CommitAsync(CancellationToken.None);
        return batch.Count;
    }

    private async Task CleanUpCatalogAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var before = now.UtcDateTime - KeepPublished;
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().ProcessedMessages
            .Where(x => x.ProcessedAt < before).ExecuteDeleteAsync(ct);
        _nextCleanUp = now + CleanUpInterval;
    }
}
