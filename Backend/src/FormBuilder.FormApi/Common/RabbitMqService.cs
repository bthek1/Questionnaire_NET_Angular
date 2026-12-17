using RabbitMQ.Client;

namespace FormBuilder.Common;

// A background service with its own connection and channel. When either is lost, RunAsync is
// cancelled and starts again on a new one. Own loop instead of the client's automatic
// recovery, which does not cover a broker that is down when the API starts.
public abstract class RabbitMqService(string url, ILogger log) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private bool _warned;

    public bool Connected { get; private set; }

    protected virtual CreateChannelOptions? ChannelOptions => null;

    // Declares what it needs, calls Ready, then works until `lost` is cancelled.
    protected abstract Task RunAsync(IChannel channel, CancellationToken lost);

    protected void Ready()
    {
        Connected = true;
        _warned = false;
        log.LogInformation("Connected to RabbitMQ.");
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(url),
            AutomaticRecoveryEnabled = false,
            ClientProvidedName = $"form-builder {GetType().Name} {Environment.MachineName} {Environment.ProcessId}",
        };
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(stopping);
                using var lost = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                connection.ConnectionShutdownAsync += (_, _) => lost.CancelAsync();
                await using var channel = await connection.CreateChannelAsync(ChannelOptions, stopping);
                // The broker can close only the channel, for example when a queue is deleted.
                channel.ChannelShutdownAsync += (_, _) => lost.CancelAsync();
                await RunAsync(channel, lost.Token);
            }
            catch (Exception e) when (!stopping.IsCancellationRequested)
            {
                if (!_warned)
                    log.LogWarning("Not working with RabbitMQ: {Reason} Trying again every {Seconds} s.",
                        e is OperationCanceledException ? "The connection was lost." : e.Message, RetryDelay.TotalSeconds);
                _warned = true;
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
}

public static class RabbitMqServices
{
    public static void AddRabbitMqService<T>(this IServiceCollection services, string url) where T : RabbitMqService
    {
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<T>(sp, url));
        services.AddHostedService(sp => sp.GetRequiredService<T>());
    }
}
