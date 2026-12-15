using RabbitMQ.Client;

namespace FormBuilder.Common;

// The names on the broker, and the queues that outlive an API instance.
public static class Topology
{
    public const string Exchange = "form-events";
    public const string ChangedKey = "form.changed";
    public const string NotifyKey = "tenant.notify";
    public const string OwnerEmailQueue = "owner-email";
    public const string DeadQueue = "owner-email.dead";

    // A message goes to the dead-letter queue when it fails this many times.
    public const int MaxAttempts = 5;

    // Settings (configuration keys):
    //   Email:RetryDelaySeconds   wait after the first failure; each later wait is one delay longer.
    //                             Default 10. An argument of the queue, so every program that
    //                             declares it needs the same value.
    public static TimeSpan RetryDelay(IConfiguration config) =>
        TimeSpan.FromSeconds(config.GetValue("Email:RetryDelaySeconds", 10.0));

    public static Task DeclareExchangeAsync(IChannel channel, CancellationToken ct) =>
        channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, cancellationToken: ct);

    // The publisher calls this too: the exchange drops a message that no queue is bound for.
    // The broker refuses a queue that exists with other arguments, so after a change here
    // delete the queue once.
    public static async Task DeclareOwnerEmailAsync(IChannel channel, TimeSpan retryDelay, CancellationToken ct)
    {
        await DeclareExchangeAsync(channel, ct);
        await channel.QueueDeclareAsync(DeadQueue, durable: true, exclusive: false, autoDelete: false,
            new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: ct);
        await channel.QueueDeclareAsync(OwnerEmailQueue, durable: true, exclusive: false, autoDelete: false,
            new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                // Counts the failures it allows; the next one is the last.
                ["x-delivery-limit"] = MaxAttempts - 1,
                // Waits 1x, 2x, 3x ... the delay, so a short outage does not use up the attempts.
                ["x-delayed-retry-type"] = "failed",
                ["x-delayed-retry-min"] = (long)retryDelay.TotalMilliseconds,
                ["x-delayed-retry-max"] = (long)retryDelay.TotalMilliseconds * MaxAttempts,
                // The default exchange routes by queue name.
                ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = DeadQueue,
                // The message leaves this queue only when the dead-letter queue has it.
                ["x-dead-letter-strategy"] = "at-least-once",
                ["x-overflow"] = "reject-publish",
            }, cancellationToken: ct);
        await channel.QueueBindAsync(OwnerEmailQueue, Exchange, NotifyKey, cancellationToken: ct);
    }
}
