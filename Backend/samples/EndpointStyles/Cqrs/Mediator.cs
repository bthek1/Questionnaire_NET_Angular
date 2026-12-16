using System.Collections.Concurrent;

namespace EndpointStyles.Cqrs;

// What MediatR does, in about 50 lines. A request names its result type; Send finds the one
// handler for the request's runtime type and wraps it in every pipeline behaviour, outermost first.

// A query reads and a command writes. To the mediator both are requests: the split is for the reader,
// and for behaviours that should only wrap one kind (a transaction around commands, say).
public interface IRequest<TResult>;
public interface IQuery<TResult> : IRequest<TResult>;
public interface ICommand<TResult> : IRequest<TResult>;

public interface IRequestHandler<in TRequest, TResult> where TRequest : IRequest<TResult>
{
    Task<TResult> Handle(TRequest request, CancellationToken ct);
}

// Cross-cutting code (logging, timing, audit, retries) that runs around every handler.
public interface IPipelineBehavior<in TRequest, TResult> where TRequest : IRequest<TResult>
{
    Task<TResult> Handle(TRequest request, Func<Task<TResult>> next, CancellationToken ct);
}

public interface IMediator
{
    Task<TResult> Send<TResult>(IRequest<TResult> request, CancellationToken ct = default);
}

public sealed class Mediator(IServiceProvider services) : IMediator
{
    // The caller knows only TResult. Bridging to the handler's two type arguments needs the
    // runtime type once; the bridge object is cached per request type.
    private static readonly ConcurrentDictionary<Type, object> Bridges = new();

    public Task<TResult> Send<TResult>(IRequest<TResult> request, CancellationToken ct = default)
    {
        var bridge = (Bridge<TResult>)Bridges.GetOrAdd(request.GetType(),
            t => Activator.CreateInstance(typeof(Bridge<,>).MakeGenericType(t, typeof(TResult)))!);
        return bridge.Send(request, services, ct);
    }

    private abstract class Bridge<TResult>
    {
        public abstract Task<TResult> Send(IRequest<TResult> request, IServiceProvider services, CancellationToken ct);
    }

    private sealed class Bridge<TRequest, TResult> : Bridge<TResult> where TRequest : IRequest<TResult>
    {
        public override Task<TResult> Send(IRequest<TResult> request, IServiceProvider services, CancellationToken ct)
        {
            var typed = (TRequest)request;
            var handler = services.GetRequiredService<IRequestHandler<TRequest, TResult>>();
            Func<Task<TResult>> next = () => handler.Handle(typed, ct);
            // Registration order is outermost first, so wrap from the last one inwards.
            foreach (var behavior in services.GetServices<IPipelineBehavior<TRequest, TResult>>().Reverse())
            {
                var inner = next;
                next = () => behavior.Handle(typed, inner, ct);
            }
            return next();
        }
    }
}
