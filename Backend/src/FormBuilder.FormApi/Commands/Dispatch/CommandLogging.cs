using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace FormBuilder.FormApi.Commands;

/// <summary>The meter of the commands. `dotnet-counters monitor -n FormBuilder.FormApi --counters FormBuilder.FormApi.Commands` shows it live.</summary>
public sealed class CommandMetrics
{
    public const string MeterName = "FormBuilder.FormApi.Commands";

    public CommandMetrics(IMeterFactory meters) =>
        Duration = meters.Create(MeterName).CreateHistogram<double>(
            "formbuilder.command.duration", unit: "ms", description: "Time of a command handler, by command and outcome.");

    public Histogram<double> Duration { get; }
}

/// <summary>
/// Times every command and records its outcome. Debug level: a respondent sends events every few
/// hundred ms, so an Information line per command would flood the log; the histogram is the record.
/// </summary>
public sealed class CommandLogging<TCommand, T>(CommandMetrics metrics, ILogger<CommandLogging<TCommand, T>> log)
    : ICommandBehavior<TCommand, T> where TCommand : ICommand<T>
{
    public async Task<CommandResult<T>> Handle(TCommand command, Func<Task<CommandResult<T>>> next, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var outcome = "error";
        try
        {
            var result = await next();
            outcome = result.Outcome;
            return result;
        }
        finally
        {
            var ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            metrics.Duration.Record(ms, new("command", typeof(TCommand).Name), new("outcome", outcome));
            log.LogDebug("{Command} {Outcome} in {Ms:F1} ms", typeof(TCommand).Name, outcome, ms);
        }
    }
}
