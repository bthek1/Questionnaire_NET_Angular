namespace FormBuilder.FormApi.Commands;

// Every write of FormApi is a command (issue #24). An endpoint builds one, sends it through the
// CommandDispatcher and maps the CommandResult to HTTP (Api/CommandHttp.cs). A handler holds the
// write and knows nothing of HTTP. Reads stay in the endpoints.

/// <summary>A write whose successful result is a <typeparamref name="T"/>.</summary>
public interface ICommand<T>;

public interface ICommandHandler<in TCommand, T> where TCommand : ICommand<T>
{
    Task<CommandResult<T>> Handle(TCommand command, CancellationToken ct);
}

/// <summary>Code that runs around every handler, such as CommandLogging.</summary>
public interface ICommandBehavior<in TCommand, T> where TCommand : ICommand<T>
{
    Task<CommandResult<T>> Handle(TCommand command, Func<Task<CommandResult<T>>> next, CancellationToken ct);
}

/// <summary>The result of a command that returns nothing, such as a delete.</summary>
public readonly record struct Unit;

/// <summary>
/// What a handler found. The texts are the ones the frontend shows, so a handler writes them
/// exactly as the endpoint did before.
/// </summary>
public abstract record CommandResult<T>
{
    private CommandResult() { }

    public sealed record Done(T Value) : CommandResult<T>;

    /// <summary>No such row for this caller. Another tenant's row is missing too.</summary>
    public sealed record NotFound(string Resource) : CommandResult<T>;

    /// <summary>A check that needs the database failed, after the request attributes passed.</summary>
    public sealed record Invalid(string Field, string[] Messages) : CommandResult<T>;

    public sealed record Conflict(string Detail) : CommandResult<T>;

    public sealed record BadRequest(string Detail) : CommandResult<T>;

    public static implicit operator CommandResult<T>(T value) => new Done(value);

    /// <summary>The name of the case, for logs and metrics: done, not_found, invalid, conflict, bad_request.</summary>
    public string Outcome => this switch
    {
        Done => "done",
        NotFound => "not_found",
        Invalid => "invalid",
        Conflict => "conflict",
        _ => "bad_request",
    };
}
