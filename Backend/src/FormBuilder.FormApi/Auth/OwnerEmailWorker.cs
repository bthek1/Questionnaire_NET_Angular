using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FormBuilder.FormApi.Auth;

// Sends the messages that ask for an email to every user of a tenant (TenantNotice). Every
// instance runs one; they share the queue, so each message goes to one of them.
public sealed class OwnerEmailWorker(
    string url, IServiceScopeFactory scopes, IConfiguration config, TimeProvider time, ILogger<OwnerEmailWorker> log)
    : RabbitMqService(url, log)
{
    private const ushort Prefetch = 10;

    // Longer than the broker can hold back a message that it delivers again.
    public static readonly TimeSpan KeepProcessed = TimeSpan.FromDays(7);

    private static readonly TimeSpan CleanUpInterval = TimeSpan.FromHours(1);

    protected override async Task RunAsync(IChannel channel, CancellationToken lost)
    {
        await Topology.DeclareOwnerEmailAsync(channel, Topology.RetryDelay(config), lost);
        await channel.BasicQosAsync(0, Prefetch, global: false, lost);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, message) => ReceiveAsync(channel, message, lost);
        // Manual acks: a message whose worker dies goes back to the queue.
        await channel.BasicConsumeAsync(Topology.OwnerEmailQueue, autoAck: false, consumer, lost);
        Ready();
        while (true)
        {
            await CleanUpAsync(lost);
            await Task.Delay(CleanUpInterval, time, lost);
        }
    }

    private async Task ReceiveAsync(IChannel channel, BasicDeliverEventArgs message, CancellationToken lost)
    {
        if (!Guid.TryParse(message.BasicProperties.MessageId, out var id) || Read(message) is not { } notice)
        {
            log.LogWarning("Moved an unreadable message to {Queue}.", Topology.DeadQueue);
            await channel.BasicRejectAsync(message.DeliveryTag, requeue: false, lost);
            return;
        }
        try
        {
            await SendOnceAsync(id, notice, lost);
        }
        catch (Exception e) when (!lost.IsCancellationRequested)
        {
            log.LogWarning(e, "Could not email the users of tenant {TenantId}.", notice.TenantId);
            // Reject, not nack: since RabbitMQ 4.3 a nack does not count towards the delivery
            // limit, so a message that always fails would come back forever.
            await channel.BasicRejectAsync(message.DeliveryTag, requeue: true, lost);
            return;
        }
        await channel.BasicAckAsync(message.DeliveryTag, multiple: false, lost);
    }

    private static TenantNotice? Read(BasicDeliverEventArgs message)
    {
        try
        {
            var notice = JsonSerializer.Deserialize<TenantNotice>(message.Body.Span, JsonSerializerOptions.Web);
            return notice is null || notice.TenantId == Guid.Empty || string.IsNullOrEmpty(notice.Subject) || string.IsNullOrEmpty(notice.Link) ? null : notice;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The row goes in before the email and is committed after it. A second worker with the same
    // message waits on the key, and a failed email takes the row with it. One gap is left: a
    // crash between the email and the commit sends the email again.
    private async Task SendOnceAsync(Guid messageId, TenantNotice notice, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var isNew = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO processed_messages (message_id, processed_at) VALUES ({messageId}, {time.GetUtcNowMicros()})
            ON CONFLICT DO NOTHING
            """, ct);
        if (isNew == 0) return;

        var users = await db.Users.Where(x => x.TenantId == notice.TenantId).ToListAsync(ct);
        if (users.Count > 0)
            await scope.ServiceProvider.GetRequiredService<IOwnerMailer>().SendNoticeAsync(users, notice, ct);
        await tx.CommitAsync(CancellationToken.None);
    }

    private async Task CleanUpAsync(CancellationToken ct)
    {
        try
        {
            var before = time.GetUtcNow().UtcDateTime - KeepProcessed;
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().ProcessedMessages
                .Where(x => x.ProcessedAt < before).ExecuteDeleteAsync(ct);
        }
        // The next one finds the same rows, and the emails go on.
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Could not delete old rows of processed_messages: {Reason}", e.Message);
        }
    }
}
