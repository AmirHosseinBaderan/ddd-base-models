namespace DDD.BaseModels;

/// <summary>Thrown when dispatching domain events fails <b>after</b> the data
/// was already committed (outermost transaction commit, or a successful
/// non-transactional save). Handlers that ran before the failing one have
/// already executed; the undelivered events stay queued in the scoped unit
/// of work and can be drained with
/// <see cref="Application.IUnitOfWork.DispatchPendingEventsAsync"/>.
/// Retained events live in memory only: if the process dies after commit,
/// undelivered events are lost — a real delivery guarantee would need a
/// transactional outbox, which is out of scope.</summary>
public sealed class DomainEventDispatchException : Exception
{
    /// <summary>Creates the exception for an undelivered-event set.</summary>
    /// <param name="undeliveredEvents">Events not yet delivered (failing event first).</param>
    /// <param name="innerException">The handler failure that stopped dispatch.</param>
    public DomainEventDispatchException(
        IReadOnlyList<IDomainEvent> undeliveredEvents, Exception innerException)
        : base("Domain event dispatch failed after the data was committed. " +
               "Treat this as 'data committed, side effects failed': do not blindly " +
               "retry the whole operation, because the write already happened. " +
               "Undelivered events remain queued for DispatchPendingEventsAsync.",
            innerException)
    {
        ArgumentNullException.ThrowIfNull(undeliveredEvents);
        ArgumentNullException.ThrowIfNull(innerException);
        UndeliveredEvents = undeliveredEvents;
    }

    /// <summary>Always <see langword="true"/>: this exception is only thrown
    /// after a successful commit/save. Callers must treat it as "data
    /// committed, side effects failed" and must not blindly retry the whole
    /// operation — the write already happened.</summary>
    public bool Committed => true;

    /// <summary>Events that were not delivered (the failing event first),
    /// still queued for <c>DispatchPendingEventsAsync</c>.</summary>
    public IReadOnlyList<IDomainEvent> UndeliveredEvents { get; }
}
