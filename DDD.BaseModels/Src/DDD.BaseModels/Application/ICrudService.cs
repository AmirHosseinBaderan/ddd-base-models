namespace DDD.BaseModels.Application;

/// <summary>Convenience CUD service for simple CRUD entities without rich
/// domain behavior. Every method saves explicitly — the <c>AndSave</c> suffix
/// is the contract; there is no non-saving variant to confuse it with.
/// Expected failures return <see cref="Result"/>: <see cref="ErrorKind.NotFound"/>
/// for a missing id, and <see cref="ErrorKind.Conflict"/> only for a
/// concurrency-token conflict. Every other database failure — including
/// unique-constraint violations — propagates as an exception, as do
/// cancellation and provider failures. For aggregates with invariants use
/// <see cref="IRepository{TAggregate}"/> plus <see cref="IUnitOfWork"/> instead.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
public interface ICrudService<TEntity> where TEntity : BaseEntity
{
    /// <summary>Inserts the entity and saves.</summary>
    /// <param name="entity">The entity to insert.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success carrying the inserted entity.</returns>
    Task<Result<TEntity>> AddAndSaveAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>Inserts the entities and saves.</summary>
    /// <param name="entities">The entities to insert.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success carrying the inserted row count.</returns>
    Task<Result<int>> AddRangeAndSaveAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    /// <summary>Saves changes to an entity that is already tracked by the
    /// current context (mutate the tracked instance first). Throws
    /// <see cref="InvalidOperationException"/> when the instance is detached;
    /// use <see cref="UpdateDetachedAndSaveAsync"/> for that case.</summary>
    /// <param name="entity">The tracked entity.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success, NotFound, or Conflict (concurrency token mismatch).</returns>
    Task<Result> UpdateAndSaveAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>Attaches a detached entity, marks the whole row modified
    /// (full-row overwrite), and saves. Clearly opt-in by name — never the
    /// default update path. Honors <see cref="IHasConcurrencyToken"/> when present.</summary>
    /// <param name="entity">The detached entity.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success or Conflict (concurrency token mismatch).</returns>
    Task<Result> UpdateDetachedAndSaveAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>Deletes by typed id and saves.</summary>
    /// <param name="id">The typed entity id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success carrying the deleted row count, or NotFound when missing.</returns>
    Task<Result<int>> DeleteAndSaveAsync(EntityId id, CancellationToken cancellationToken = default);

    /// <summary>Deletes the entity and saves.</summary>
    /// <param name="entity">The entity to delete.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success carrying the deleted row count.</returns>
    Task<Result<int>> DeleteAndSaveAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>Deletes the entities and saves.</summary>
    /// <param name="entities">The entities to delete.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success carrying the deleted row count.</returns>
    Task<Result<int>> DeleteRangeAndSaveAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);
}
