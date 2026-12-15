namespace DDD.BaseModels.Service;

[Obsolete("Use IUnitOfWork, ITransactionRunner, IRepository<T> or ICrudService<T> (DDD.BaseModels.Application) instead of IBaseCud. See README: Migrating from IBaseCud.", false, DiagnosticId = "DDDOBS001")]
public interface IBaseCud<TContext, TEntity> : IAsyncDisposable where TEntity : BaseEntity where TContext : DbContext
{
    Task<bool> InsertAsync(TEntity entity, CancellationToken cancellationToken = default);

    Task<bool> InsertAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(object id, CancellationToken cancellationToken = default);

    /// <summary>Deletes the entity with the given typed <see cref="EntityId"/>.</summary>
    Task<bool> DeleteAsync(EntityId id, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(TEntity entity, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Expression<Func<TEntity, bool>> where, CancellationToken cancellationToken = default);

    Task<bool> SaveAsync(CancellationToken cancellationToken = default);

    /// <summary>True while an explicit transaction started by this service is active
    /// (operations are deferred until <see cref="CommitAsync"/>).</summary>
    bool IsInTransaction { get; }

    Task<bool> BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts a transaction with the given <paramref name="options"/> (isolation level).
    /// If a transaction is already active the call is a no-op and the existing transaction is joined.</summary>
    Task<bool> BeginTransactionAsync(CudTransactionOptions? options, CancellationToken cancellationToken = default);

    Task<bool> CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="work"/> inside a transaction: begins a transaction, executes the work
    /// (CUD operations are deferred), then commits when the work returns <c>true</c> and rolls back
    /// when it returns <c>false</c>. If the work throws, the transaction is rolled back and the
    /// exception is rethrown. When a transaction is already active, the work simply joins it —
    /// no nested transaction is started and commit/rollback stay with the outer caller.
    /// </summary>
    /// <returns>The commit result, or <c>false</c> when the work returned <c>false</c> (rolled back).</returns>
    Task<bool> ExecuteInTransactionAsync(Func<Task<bool>> work, CudTransactionOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="work"/> inside a transaction and returns its result: begins a transaction,
    /// executes the work, then commits and returns the result. If the work throws, the transaction is
    /// rolled back and the exception is rethrown; if the commit itself fails, an
    /// <see cref="InvalidOperationException"/> is thrown. When a transaction is already active, the work
    /// simply joins it — no nested transaction is started and commit/rollback stay with the outer caller.
    /// </summary>
    Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> work, CudTransactionOptions? options = null,
        CancellationToken cancellationToken = default);

    Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound, Func<TEntity?, Task<TResult>> final,
        Func<TEntity, TEntity> update, CancellationToken cancellationToken = default);

    Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound, Func<TEntity?, TResult> final,
        Func<TEntity, TEntity> update, CancellationToken cancellationToken = default);

    /// <summary>Typed-key variant of the object-id UpdateAsync overload (async final).</summary>
    Task<TResult> UpdateAsync<TResult>(EntityId id, Func<TResult> notFound, Func<TEntity?, Task<TResult>> final,
        Func<TEntity, TEntity> update, CancellationToken cancellationToken = default);

    /// <summary>Typed-key variant of the object-id UpdateAsync overload (sync final).</summary>
    Task<TResult> UpdateAsync<TResult>(EntityId id, Func<TResult> notFound, Func<TEntity?, TResult> final,
        Func<TEntity, TEntity> update, CancellationToken cancellationToken = default);

    Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity, bool>> existExpression,
        Func<TResult> exist, Func<TEntity> create, Func<TEntity?, TResult> final,
        CancellationToken cancellationToken = default);

    Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity, bool>> existExpression,
        Func<TResult> exist, Func<TEntity> create, Func<TEntity?, Task<TResult>> final,
        CancellationToken cancellationToken = default);
}