using System.Text.Json;
using System.Threading.Channels;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using FormBuilder.Api.Messaging;

namespace FormBuilder.Api.Live;

// Carries signals between API instances (publish/subscribe). Each instance publishes to the
// topic exchange and reads its own copy of every signal from its own queue, because each
// holds different streams. Used when RABBITMQ_URL is set.
public sealed class RabbitMqFormSignals(string url, FormStreams streams, Outbox outbox, ILogger<RabbitMqFormSignals> log)
    : RabbitMqService(url, log), IFormSignals
{
    // Requests never wait for the broker. One reader, because a RabbitMQ channel must not
    // publish concurrently. Full means a long outage: the newest signals matter most.
    private readonly Channel<FormSignal> _outgoing = Channel.CreateBounded<FormSignal>(
        new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
        dropped => log.LogWarning("Dropped a live signal for form {FormId}: the broker is not reachable.", dropped.FormId));
    private FormSignal? _unsent;

    public void Publish(FormSignal signal)
    {
        // The browsers of this instance do not need the broker.
        if (!Connected) streams.Publish(signal);
        // The submit stored its message in the outbox, because the owner's email needs it too.
        if (signal.Submitted) outbox.Wake(signal.TenantId);
        else _outgoing.Writer.TryWrite(signal);
    }

    protected override async Task RunAsync(IChannel channel, CancellationToken lost)
    {
        await Topology.DeclareExchangeAsync(channel, lost);
        await SubscribeAsync(channel, lost);
        Ready();
        // This instance heard nothing while it was away, so its browsers must look.
        streams.PublishToAll();
        await SendAsync(channel, lost);
    }

    private async Task SubscribeAsync(IChannel channel, CancellationToken ct)
    {
        // Exclusive and auto-delete: the queue belongs to this connection and goes away with it.
        var queue = $"live.{Environment.MachineName}.{Guid.NewGuid().ToString("N")[..8]}";
        await channel.QueueDeclareAsync(queue, durable: false, exclusive: true, autoDelete: true, cancellationToken: ct);
        await channel.QueueBindAsync(queue, Topology.Exchange, "form.*", cancellationToken: ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, message) =>
        {
            try
            {
                streams.Publish(JsonSerializer.Deserialize<FormSignal>(message.Body.Span, JsonSerializerOptions.Web)
                    ?? throw new JsonException("The message is null."));
            }
            catch (JsonException e)
            {
                log.LogWarning("Skipped an unreadable message on {Key}: {Reason}", message.RoutingKey, e.Message);
            }
            return Task.CompletedTask;
        };
        // autoAck: the queue dies with this instance, so there is nobody to redeliver to.
        await channel.BasicConsumeAsync(queue, autoAck: true, consumer, ct);
    }

    private async Task SendAsync(IChannel channel, CancellationToken ct)
    {
        while (true)
        {
            // Kept until it is sent, so a lost connection does not lose the signal in hand.
            _unsent ??= await _outgoing.Reader.ReadAsync(ct);
            await channel.BasicPublishAsync(Topology.Exchange, Topology.ChangedKey,
                JsonSerializer.SerializeToUtf8Bytes(_unsent, JsonSerializerOptions.Web), ct);
            _unsent = null;
        }
    }
}
