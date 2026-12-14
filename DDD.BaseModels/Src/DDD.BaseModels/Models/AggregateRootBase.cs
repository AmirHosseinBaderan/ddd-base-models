namespace DDD.BaseModels;

public abstract class AggregateRootBase : BaseEntity, IAggregateRoot
{
    public ICollection<IDomainEvent> Events => [.. _events];

    private readonly List<IDomainEvent> _events;

    protected AggregateRootBase()
    {
        _events = [];
    }

    public void ClearEvents() => _events.Clear();

    /// <summary>Removes one event by reference identity (event records may be
    /// equal by value; delivery tracking is per instance). Used by the EF
    /// unit-of-work queue after successful dispatch.</summary>
    internal bool RemoveEvent(IDomainEvent domainEvent)
    {
        for (var i = 0; i < _events.Count; i++)
            if (ReferenceEquals(_events[i], domainEvent))
            {
                _events.RemoveAt(i);
                return true;
            }

        return false;
    }

    protected void AddEvent<TDomainEvent>(TDomainEvent @event)
        where TDomainEvent : IDomainEvent => _events.Add(@event);
}
