namespace DDD.BaseModels.Application;

/// <summary>Persists pending changes tracked by the current scope.
/// Failures (including cancellation) throw — there is no boolean result and
/// no swallowed exception; expected business outcomes belong in
/// <see cref="Result"/> values returned by handlers/services.
/// <para>Domain-event timing (binding): the implementation keeps a scoped
/// pending-event queue. Events are snapshotted <b>before</b> saving (entities
/// removed by the save are detached afterwards, so a post-save tracker scan
/// would lose their events). Inside an active transaction this method saves
/// but <b>never dispatches</b>; dispatch happens only after the outermost
/// commit, or after a successful save outside any transaction. If the save
/// or commit fails, the snapshot is discarded and aggregates keep their
/// events. After a successful dispatch point, each delivered event is
/// removed from its aggregate and from the queue; events raised by handlers
/// during a dispatch pass are enqueued at pass end (aggregates tracked by
/// this unit of work's own context only — handlers run in a fresh scope with
/// their own DbContext) and wait for the next save or
/// <see cref="DispatchPendingEventsAsync"/>. A handler failure after a
/// successful commit/save surfaces as <see cref="DomainEventDispatchException"/>
/// (data committed, side effects failed) — see that type for the no-delivery-
/// guarantee contract. Calling the DbContext's own SaveChangesAsync directly
/// bypasses this unit of work: pending events are not dispatched until a
/// later save through this interface.</para></summary>
public interface IUnitOfWork
{
    /// <summary>Saves pending changes. Inside an active transaction this
    /// saves without dispatching events; outside one, a successful save is
    /// followed by dispatch of the snapshotted events.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the save (and any due dispatch) finished.</returns>
    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Drains the scoped pending-event queue only (no change-tracker
    /// rescan, so events of unsaved aggregates never dispatch) — the
    /// retry/manual path after a post-commit handler failure. No-op while a
    /// transaction is active; throws <see cref="DomainEventDispatchException"/>
    /// on handler failure.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the queue is drained.</returns>
    Task DispatchPendingEventsAsync(CancellationToken cancellationToken = default);
}
