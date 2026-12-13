using System.Text;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Messaging;

// Publishes the rows of outbox_messages, and marks each batch once the broker has confirmed it.
// A crash in between publishes a row again, so consumers must accept a message twice.
public sealed class OutboxDispatcher(
    string url, Outbox outbox, IServiceScopeFactory scopes, IConfiguration config, TimeProvider time, ILogger<OutboxDispatcher> log)
    : RabbitMqService(url, log)
{
    public static readonly TimeSpan KeepPublished = TimeSpan.FromDays(7);

    private const int BatchSize = 50;
    // Finds rows of an instance that stopped before it could publish them.
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CleanUpInterval = TimeSpan.FromHours(1);

    private DateTimeOffset _nextCleanUp;

    // With tracking, BasicPublishAsync returns when the broker has the message, and throws if not.
    protected override CreateChannelOptions ChannelOptions { get; } =
        new(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);

    protected override async Task RunAsync(IChannel channel, CancellationToken lost)
    {
        await Topology.DeclareOwnerEmailAsync(channel, OwnerEmailWorker.RetryDelay(config), lost);
        Ready();
        while (true)
        {
            foreach (var tenant in await Database.TenantIdsAsync(scopes, config, lost))
                while (await PublishBatchAsync(channel, tenant, lost) == BatchSize) { }
            await CleanUpAsync(lost);
            await outbox.WaitAsync(PollInterval, lost);
        }
    }

    private async Task<int> PublishBatchAsync(IChannel channel, Guid tenant, CancellationToken ct)
    {
        await using var scope = scopes.CreateTenantScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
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

    private async Task CleanUpAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (now < _nextCleanUp) return;
        var before = now.UtcDateTime - KeepPublished;
        foreach (var tenant in await Database.TenantIdsAsync(scopes, config, ct))
        {
            await using var tenantScope = scopes.CreateTenantScope(tenant);
            await tenantScope.ServiceProvider.GetRequiredService<TenantDbContext>().OutboxMessages
                .Where(x => x.PublishedAt < before).ExecuteDeleteAsync(ct);
        }
        await using var scope = scopes.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        await catalog.ProcessedMessages.Where(x => x.ProcessedAt < before).ExecuteDeleteAsync(ct);
        _nextCleanUp = now + CleanUpInterval;
    }
}
