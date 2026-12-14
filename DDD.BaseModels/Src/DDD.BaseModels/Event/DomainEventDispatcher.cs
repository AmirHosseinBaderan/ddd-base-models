using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace DDD.BaseModels;

/// <summary>Default <see cref="IDomainEventDispatcher"/>: resolves handlers
/// from a fresh DI scope (so post-commit handlers get their own scoped
/// services) and invokes them sequentially per event, in registration order.
/// The per-event-type invoker is built once via a generic helper and cached;
/// dispatch goes through the strongly typed <see cref="IDomainEventHandler{T}"/>
/// interface — no <c>dynamic</c>, so non-public handler types work too.
/// Handler exceptions propagate to the caller.</summary>
public class DomainEventDispatcher(IServiceProvider serviceProvider) : IDomainEventDispatcher
{
    private static readonly ConcurrentDictionary<Type,
        Func<IServiceProvider, IDomainEvent, CancellationToken, Task>> Invokers = new();

    private static readonly MethodInfo DispatchTypedMethod =
        typeof(DomainEventDispatcher).GetMethod(
            nameof(DispatchTypedAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Dispatches each event to its handlers, sequentially.</summary>
    /// <param name="events">Events to dispatch, in order.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A task that completes when all handlers ran.</returns>
    public async Task DispatchAsync(IEnumerable<IDomainEvent> events, CancellationToken ct = default)
    {
        using var scope = serviceProvider.CreateScope();
        var scopedProvider = scope.ServiceProvider;

        foreach (var domainEvent in events)
        {
            var invoker = Invokers.GetOrAdd(domainEvent.GetType(), BuildInvoker);
            await invoker(scopedProvider, domainEvent, ct);
        }
    }

    private static Func<IServiceProvider, IDomainEvent, CancellationToken, Task> BuildInvoker(
        Type eventType)
    {
        var closed = DispatchTypedMethod.MakeGenericMethod(eventType);
        return (provider, domainEvent, ct) =>
            (Task)closed.Invoke(null, [provider, domainEvent, ct])!;
    }

    private static async Task DispatchTypedAsync<TEvent>(
        IServiceProvider provider, IDomainEvent domainEvent, CancellationToken ct)
        where TEvent : IDomainEvent
    {
        if (domainEvent is not TEvent typedEvent)
            throw new InvalidOperationException(
                $"Event of type '{domainEvent.GetType().FullName}' cannot be dispatched as '{typeof(TEvent).FullName}'.");

        foreach (var handler in provider.GetServices<IDomainEventHandler<TEvent>>())
            await handler.HandleAsync(typedEvent, ct);
    }
}
