using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;
using FormBuilder.Api.Live;

namespace FormBuilder.Api.Messaging;

// Emails the owner when their form is submitted. Every API instance runs one; they share the
// queue, so each message goes to one of them.
// Settings (configuration keys):
//   FRONTEND_URL              start of the link in the email. Default http://localhost:4200.
//   Email:RetryDelaySeconds   wait after the first failure; each later wait is one delay longer.
//                             Default 10. An argument of the queue, see Topology.
public sealed class OwnerEmailWorker(
    string url, IServiceScopeFactory scopes, IConfiguration config, TimeProvider time, ILogger<OwnerEmailWorker> log)
    : RabbitMqService(url, log)
{
    private const ushort Prefetch = 10;

    private readonly string _frontend = (config["FRONTEND_URL"] ?? "http://localhost:4200").TrimEnd('/');

    public static TimeSpan RetryDelay(IConfiguration config) =>
        TimeSpan.FromSeconds(config.GetValue("Email:RetryDelaySeconds", 10.0));

    protected override async Task RunAsync(IChannel channel, CancellationToken lost)
    {
        await Topology.DeclareOwnerEmailAsync(channel, RetryDelay(config), lost);
        await channel.BasicQosAsync(0, Prefetch, global: false, lost);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, message) => ReceiveAsync(channel, message, lost);
        // Manual acks: a message whose worker dies goes back to the queue.
        await channel.BasicConsumeAsync(Topology.OwnerEmailQueue, autoAck: false, consumer, lost);
        Ready();
        await Task.Delay(Timeout.Infinite, lost);
    }

    private async Task ReceiveAsync(IChannel channel, BasicDeliverEventArgs message, CancellationToken lost)
    {
        if (!Guid.TryParse(message.BasicProperties.MessageId, out var id) || FormId(message) is not { } formId)
        {
            log.LogWarning("Moved an unreadable message to {Queue}.", Topology.DeadQueue);
            await channel.BasicRejectAsync(message.DeliveryTag, requeue: false, lost);
            return;
        }
        try
        {
            await SendOnceAsync(id, formId, lost);
        }
        catch (Exception e) when (!lost.IsCancellationRequested)
        {
            log.LogWarning(e, "Could not email the owner of form {FormId}.", formId);
            // Reject, not nack: since RabbitMQ 4.3 a nack does not count towards the delivery
            // limit, so a message that always fails would come back forever.
            await channel.BasicRejectAsync(message.DeliveryTag, requeue: true, lost);
            return;
        }
        await channel.BasicAckAsync(message.DeliveryTag, multiple: false, lost);
    }

    private static Guid? FormId(BasicDeliverEventArgs message)
    {
        try
        {
            var id = JsonSerializer.Deserialize<FormSignal>(message.Body.Span, JsonSerializerOptions.Web)?.FormId;
            return id == Guid.Empty ? null : id;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The row goes in before the email and is committed after it. A second worker with the same
    // message waits on the key, and a failed email takes the row with it. One gap is left: a
    // crash between the email and the commit sends the email again.
    private async Task SendOnceAsync(Guid messageId, Guid formId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        await using var tx = await catalog.Database.BeginTransactionAsync(ct);
        var isNew = await catalog.Database.ExecuteSqlAsync($"""
            INSERT INTO processed_messages (message_id, processed_at) VALUES ({messageId}, {time.GetUtcNowMicros()})
            ON CONFLICT DO NOTHING
            """, ct);
        if (isNew == 0) return;

        // Nobody to tell when the form was deleted or its type has no tenant.
        var tenantId = await scope.ServiceProvider.GetRequiredService<TenantDbContext>().Forms
            .Where(x => x.Id == formId).Select(x => x.FormType.TenantId).FirstOrDefaultAsync(ct);
        var users = await catalog.Users.Where(x => x.TenantId == tenantId).ToListAsync(ct);
        if (users.Count > 0)
            await scope.ServiceProvider.GetRequiredService<IOwnerMailer>()
                .SendFormSubmittedAsync(users, $"{_frontend}/forms/{formId}/results", ct);
        await tx.CommitAsync(CancellationToken.None);
    }
}
