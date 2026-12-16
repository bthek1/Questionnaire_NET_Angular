using System.Diagnostics;

namespace EndpointStyles.Cqrs;

// The reason teams pick a mediator: one class times and logs every query and command,
// and no handler or endpoint mentions it.
public sealed class LoggingBehavior<TRequest, TResult>(ILogger<LoggingBehavior<TRequest, TResult>> log)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> Handle(TRequest request, Func<Task<TResult>> next, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var result = await next();
        log.LogInformation("{Request} -> {Result} in {Ms:F1} ms",
            typeof(TRequest).Name, result?.GetType().Name, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return result;
    }
}
