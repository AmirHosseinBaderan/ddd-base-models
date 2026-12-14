namespace DDD.BaseModels.Application;

/// <summary>Write-side repository for one aggregate type. Deliberately
/// minimal: there is no Update (mutations of tracked aggregates persist via
/// <see cref="IUnitOfWork.SaveChangesAsync"/>), no query surface (queries
/// belong in specifications/handlers over the application's own query access),
/// and no save (nothing here flushes implicitly). Aggregates with rich
/// invariants expose their own narrow repository extending this interface
/// with invariant-specific methods.</summary>
/// <typeparam name="TAggregate">The aggregate root type.</typeparam>
public interface IRepository<TAggregate> where TAggregate : AggregateRootBase
{
    /// <summary>Gets the tracked or persisted aggregate by typed id, or
    /// <see langword="null"/> when it does not exist (callers map that to
    /// <see cref="Error.NotFound(string, string)"/> or throw per their layer).</summary>
    /// <param name="id">The typed entity id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The aggregate, or null when missing.</returns>
    Task<TAggregate?> GetAsync(EntityId id, CancellationToken cancellationToken = default);

    /// <summary>Starts tracking a new aggregate for insertion on the next save.</summary>
    /// <param name="aggregate">The aggregate root.</param>
    void Add(TAggregate aggregate);

    /// <summary>Marks a tracked aggregate for deletion on the next save.</summary>
    /// <param name="aggregate">The aggregate root.</param>
    void Remove(TAggregate aggregate);
}
