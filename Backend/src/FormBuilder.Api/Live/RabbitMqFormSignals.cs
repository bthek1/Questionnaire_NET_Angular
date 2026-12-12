using System.Text.Json;
using System.Threading.Channels;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FormBuilder.Api.Live;

// Carries signals between API instances (publish/subscribe). Each instance publishes to the
// topic exchange and reads its own copy of every signal from its own queue, because each
// holds different streams. Used when RABBITMQ_URL is set.
public sealed class RabbitMqFormSignals(string url, FormStreams streams, ILogger<RabbitMqFormSignals> log)
    : BackgroundService, IFormSignals
{
    public const string Exchange = "form-events";
    public const string ChangedKey = "form.changed";
    public const string SubmittedKey = "form.submitted";

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    // Requests never wait for the broker. One reader, because a RabbitMQ channel must not
    // publish concurrently. Full means a long outage: the newest signals matter most.
    private readonly Channel<FormSignal> _outgoing = Channel.CreateBounded<FormSignal>(
        new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
        dropped => log.LogWarning("Dropped a live signal for form {FormId}: the broker is not reachable.", dropped.FormId));
    private FormSignal? _unsent;

    public bool Connected { get; private set; }

    public void Publish(FormSignal signal)
    {
        // The browsers of this instance do not need the broker.
        if (!Connected) streams.Publish(signal);
        _outgoing.Writer.TryWrite(signal);
    }

    // Own loop instead of the client's automatic recovery, which does not cover a broker that
    // is down when the API starts.
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(url),
            AutomaticRecoveryEnabled = false,
            ClientProvidedName = $"form-builder api {Environment.MachineName} {Environment.ProcessId}",
        };
        var warned = false;
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(stopping);
                using var lost = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                connection.ConnectionShutdownAsync += (_, _) => lost.CancelAsync();
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stopping);

                await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, cancellationToken: lost.Token);
                await SubscribeAsync(channel, lost.Token);
                Connected = true;
                warned = false;
                log.LogInformation("Connected to RabbitMQ.");
                // This instance heard nothing while it was away, so its browsers must look.
                streams.PublishToAll();

                await SendAsync(channel, lost.Token);
            }
            catch (Exception e) when (!stopping.IsCancellationRequested)
            {
                if (!warned) log.LogWarning("No connection to RabbitMQ: {Reason}. Trying again every {Seconds} s.", e.Message, RetryDelay.TotalSeconds);
                warned = true;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                Connected = false;
            }
            await Task.Delay(RetryDelay, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task SubscribeAsync(IChannel channel, CancellationToken ct)
    {
        // Exclusive and auto-delete: the queue belongs to this connection and goes away with it.
        var queue = $"live.{Environment.MachineName}.{Guid.NewGuid().ToString("N")[..8]}";
        await channel.QueueDeclareAsync(queue, durable: false, exclusive: true, autoDelete: true, cancellationToken: ct);
        await channel.QueueBindAsync(queue, Exchange, "form.*", cancellationToken: ct);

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
            await channel.BasicPublishAsync(Exchange, _unsent.Submitted ? SubmittedKey : ChangedKey,
                JsonSerializer.SerializeToUtf8Bytes(_unsent, JsonSerializerOptions.Web), ct);
            _unsent = null;
        }
    }
}
