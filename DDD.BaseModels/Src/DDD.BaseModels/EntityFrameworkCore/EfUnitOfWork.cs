using DDD.BaseModels.Application;
using Microsoft.EntityFrameworkCore;

namespace DDD.BaseModels.EntityFrameworkCore;

/// <summary>EF Core <see cref="IUnitOfWork"/> over a scoped <typeparamref name="TContext"/>.
/// Owns the scoped pending-event queue: events are snapshotted before saving
/// (keyed by event instance reference, so repeated saves never queue the same
/// event twice), dispatch happens only after the outermost commit or a
/// successful save outside any transaction, and each successfully dispatched
/// event is removed from its aggregate and from the queue. Handler failures
/// after a successful save throw <see cref="DomainEventDispatchException"/>
/// with the undelivered events still queued — see <see cref="IUnitOfWork"/>
/// for the full contract. Cancellation always propagates.</summary>
/// <typeparam name="TContext">The consumer's DbContext type.</typeparam>
public sealed class EfUnitOfWork<TContext>(TContext context, IDomainEventDispatcher dispatcher)
    : IUnitOfWork
    where TContext : DbContext
{
    private readonly List<(AggregateRootBase Aggregate, IDomainEvent Event)> _pending = [];

    private readonly HashSet<IDomainEvent> _queued =
        new(ReferenceEqualityComparer.Instance);

    /// <inheritdoc />
    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // EF Core may skip the token check when nothing is pending.
        cancellationToken.ThrowIfCancellationRequested();

        var added = SnapshotPendingEvents();
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Save failed: discard this snapshot; aggregates keep their events
            // and a later successful save snapshots them again.
            Discard(added);
            throw;
        }

        if (context.Database.CurrentTransaction is not null)
            return; // Saved inside a transaction: never dispatch here.

        await DispatchQueueAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task DispatchPendingEventsAsync(CancellationToken cancellationToken = default)
    {
        // Drains only the queue (no tracker rescan: unsaved aggregates' events
        // must not dispatch). No-op while a transaction is active.
        if (context.Database.CurrentTransaction is not null)
            return;

        await DispatchQueueAsync(cancellationToken);
    }

    /// <summary>Discards every queued event (used by the transaction runner
    /// on rollback/retry: aggregates keep their events, the queue forgets them).</summary>
    internal void DiscardPendingEvents()
    {
        _pending.Clear();
        _queued.Clear();
    }

    private async Task DispatchQueueAsync(CancellationToken cancellationToken)
    {
        if (_pending.Count == 0)
            return;

        var pass = _pending.ToList();
        try
        {
            foreach (var (aggregate, domainEvent) in pass)
            {
                await dispatcher.DispatchAsync([domainEvent], cancellationToken);
                aggregate.RemoveEvent(domainEvent);
                RemoveQueued(aggregate, domainEvent);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Keep events raised by handlers during this pass queued for retry.
            EnqueueNewEventsFrom(pass.Select(p => p.Aggregate));
            throw new DomainEventDispatchException(
                _pending.Select(p => p.Event).ToList(), ex);
        }

        // Events raised by handlers during dispatch wait for the next pass:
        // enqueue them now, dispatch them on the next save/drain.
        EnqueueNewEventsFrom(pass.Select(p => p.Aggregate));
    }

    private List<(AggregateRootBase Aggregate, IDomainEvent Event)> SnapshotPendingEvents()
    {
        var added = new List<(AggregateRootBase Aggregate, IDomainEvent Event)>();
        foreach (var entry in context.ChangeTracker.Entries<AggregateRootBase>().ToList())
            EnqueueEvents(entry.Entity, added);

        return added;
    }

    private void EnqueueNewEventsFrom(IEnumerable<AggregateRootBase> aggregates)
    {
        var seen = new HashSet<AggregateRootBase>(ReferenceEqualityComparer.Instance);
        foreach (var aggregate in aggregates)
            if (seen.Add(aggregate))
                EnqueueEvents(aggregate, null);
    }

    private void EnqueueEvents(AggregateRootBase aggregate,
        List<(AggregateRootBase Aggregate, IDomainEvent Event)>? added)
    {
        foreach (var domainEvent in aggregate.Events)
        {
            if (!_queued.Add(domainEvent))
                continue;

            var item = (aggregate, domainEvent);
            _pending.Add(item);
            added?.Add(item);
        }
    }

    private void RemoveQueued(AggregateRootBase aggregate, IDomainEvent domainEvent)
    {
        _queued.Remove(domainEvent);
        for (var i = 0; i < _pending.Count; i++)
            if (ReferenceEquals(_pending[i].Aggregate, aggregate)
                && ReferenceEquals(_pending[i].Event, domainEvent))
            {
                _pending.RemoveAt(i);
                return;
            }
    }

    private void Discard(List<(AggregateRootBase Aggregate, IDomainEvent Event)> added)
    {
        foreach (var (aggregate, domainEvent) in added)
            RemoveQueued(aggregate, domainEvent);
    }
}
