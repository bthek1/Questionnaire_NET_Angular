using System.Collections.Concurrent;

namespace FormBuilder.FormApi.Commands;

/// <summary>
/// Finds the handler of a command and runs it inside every behaviour, the first registered
/// outermost. Scoped: handlers come from the request's services, with its TenantDbContext.
/// </summary>
public sealed class CommandDispatcher(IServiceProvider services)
{
    // The caller knows only T. The handler needs the command's runtime type as well, so a bridge
    // per command type is built once and cached.
    private static readonly ConcurrentDictionary<Type, object> Bridges = new();

    public Task<CommandResult<T>> Send<T>(ICommand<T> command, CancellationToken ct = default)
    {
        var bridge = (Bridge<T>)Bridges.GetOrAdd(command.GetType(),
            type => Activator.CreateInstance(typeof(Bridge<,>).MakeGenericType(type, typeof(T)))!);
        return bridge.Send(command, services, ct);
    }

    private abstract class Bridge<T>
    {
        public abstract Task<CommandResult<T>> Send(ICommand<T> command, IServiceProvider services, CancellationToken ct);
    }

    private sealed class Bridge<TCommand, T> : Bridge<T> where TCommand : ICommand<T>
    {
        public override Task<CommandResult<T>> Send(ICommand<T> command, IServiceProvider services, CancellationToken ct)
        {
            var typed = (TCommand)command;
            var handler = services.GetService<ICommandHandler<TCommand, T>>()
                ?? throw new InvalidOperationException($"{typeof(TCommand).Name} has no handler. Add a class that implements ICommandHandler<{typeof(TCommand).Name}, {typeof(T).Name}>.");
            Func<Task<CommandResult<T>>> next = () => handler.Handle(typed, ct);
            foreach (var behavior in services.GetServices<ICommandBehavior<TCommand, T>>().Reverse())
            {
                var inner = next;
                next = () => behavior.Handle(typed, inner, ct);
            }
            return next();
        }
    }
}
