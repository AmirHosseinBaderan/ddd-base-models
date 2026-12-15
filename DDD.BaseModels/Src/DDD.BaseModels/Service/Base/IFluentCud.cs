using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using DDD.BaseModels;
using Microsoft.EntityFrameworkCore;

namespace DDD.BaseModels.Service;

/// <summary>
/// Fluent CUD service that merges the classic <see cref="IBaseCud{TContext,TEntity}"/>
/// operations with domain-event dispatching.
/// Every mutating call returns an <see cref="IFluentCudOperation{TContext,TEntity}"/>
/// which is awaitable and can be chained with <c>DispatchEvent</c> before being awaited.
/// </summary>
/// <example>
/// await _cud.AddAsync(entity)
///     .DispatchEvent(condition, whenTrue: () => new CreatedEvent(), whenFalse: () => new SkippedEvent());
/// </example>
[Obsolete("Use IUnitOfWork, ITransactionRunner, IRepository<T> or ICrudService<T> (DDD.BaseModels.Application) and raise events on the aggregate instead of IFluentCud. See README: Migrating from IBaseCud.", false, DiagnosticId = "DDDOBS001")]
public interface IFluentCud<TContext, TEntity> : IAsyncDisposable
    where TEntity : BaseEntity
    where TContext : DbContext
{
    IFluentCudOperation<TContext, TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default);

    IFluentCudOperation<TContext, TEntity> AddAsync(IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default);

    IFluentCudOperation<TContext, TEntity> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default);

    IFluentCudOperation<TContext, TEntity> UpdateAsync(IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default);

    IFluentCudOperation<TContext, TEntity> DeleteAsync(object id, CancellationToken cancellationToken = default);

    /// <summary>Deletes the entity with the given typed <see cref="EntityId"/>.</summary>
    IFluentCudOperation<TContext, TEntity> DeleteAsync(EntityId id, CancellationToken cancellationToken = default);

    IFluentCudOperation<TContext, TEntity> DeleteAsync(TEntity entity, CancellationToken cancellationToken = default);

    IFluentCudOperation<TContext, TEntity> DeleteAsync(IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default);

    IFluentCudOperation<TContext, TEntity> DeleteAsync(Expression<Func<TEntity, bool>> where,
        CancellationToken cancellationToken = default);

    /// <summary>True while a transaction started through this service is active
    /// (operations are deferred until <see cref="CommitAsync"/>).</summary>
    bool IsInTransaction { get; }

    /// <summary>Starts a transaction so subsequent operations are deferred until <see cref="CommitAsync"/>.</summary>
    Task<bool> BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts a transaction with the given <paramref name="options"/>. If a transaction is
    /// already active the call is a no-op and the existing transaction is joined.</summary>
    Task<bool> BeginTransactionAsync(CudTransactionOptions? options, CancellationToken cancellationToken = default);

    /// <summary>Commits all pending changes as a single transactional unit.</summary>
    Task<bool> CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>Rolls back the active transaction and discards pending changes.</summary>
    Task RollbackAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="work"/> inside a transaction (see
    /// <see cref="IBaseCud{TContext,TEntity}.ExecuteInTransactionAsync(Func{Task{bool}}, CudTransactionOptions, CancellationToken)"/>):
    /// commits when the work returns <c>true</c>, rolls back when it returns <c>false</c> or throws.
    /// Note that fluent event dispatches fire as each operation runs, before the commit.
    /// </summary>
    Task<bool> ExecuteInTransactionAsync(Func<Task<bool>> work, CudTransactionOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="work"/> inside a transaction and returns its result (see
    /// <see cref="IBaseCud{TContext,TEntity}.ExecuteInTransactionAsync{TResult}(Func{Task{TResult}}, CudTransactionOptions, CancellationToken)"/>).
    /// Note that fluent event dispatches fire as each operation runs, before the commit.
    /// </summary>
    Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> work, CudTransactionOptions? options = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The result of a fluent CUD operation. It is awaitable (returns the success of the
/// underlying CUD operation) and supports chaining one or more <c>DispatchEvent</c> calls
/// that are executed after the CUD operation completes.
/// </summary>
[Obsolete("Raise events on the aggregate and let the unit of work dispatch after commit instead of DispatchEvent. See README: Migrating from IBaseCud.", false, DiagnosticId = "DDDOBS001")]
public interface IFluentCudOperation<TContext, TEntity>
    where TEntity : BaseEntity
    where TContext : DbContext
{
    /// <summary>Dispatches <paramref name="whenTrue"/> when <paramref name="condition"/> is
    /// <c>true</c>, otherwise <paramref name="whenFalse"/>. Only dispatched when the CUD succeeded.</summary>
    IFluentCudOperation<TContext, TEntity> DispatchEvent(bool condition, Func<IDomainEvent> whenTrue,
        Func<IDomainEvent> whenFalse);

    /// <summary>Dispatches <paramref name="event"/> only when <paramref name="condition"/> is <c>true</c>
    /// and the CUD succeeded.</summary>
    IFluentCudOperation<TContext, TEntity> DispatchEventIf(bool condition, Func<IDomainEvent> @event);

    /// <summary>Dispatches <paramref name="event"/> when the CUD succeeded.</summary>
    IFluentCudOperation<TContext, TEntity> DispatchEvent(Func<IDomainEvent> @event);

    /// <summary>Dispatches an event chosen from the CUD result (always, success or failure).</summary>
    IFluentCudOperation<TContext, TEntity> DispatchEvent(Func<bool, IDomainEvent> onResult);

    /// <summary>Runs the CUD operation and all queued event dispatches, returning the CUD success.</summary>
    Task<bool> ExecuteAsync();

    /// <summary>Makes the operation directly awaitable; running the CUD operation and queued dispatches.</summary>
    TaskAwaiter<bool> GetAwaiter();
}
