using DDD.BaseModels.Application;
using Microsoft.EntityFrameworkCore;

namespace DDD.BaseModels.EntityFrameworkCore;

/// <summary>EF Core <see cref="IRepository{TAggregate}"/> over a scoped
/// <typeparamref name="TContext"/>. Reads go through <c>FindAsync</c> (tracker
/// first, then database); <see cref="Add"/>/<see cref="Remove"/> only change
/// tracking — this type never saves. Persist via <see cref="IUnitOfWork"/>.</summary>
/// <typeparam name="TContext">The consumer's DbContext type.</typeparam>
/// <typeparam name="TAggregate">The aggregate root type.</typeparam>
public class EfRepository<TContext, TAggregate>(TContext context)
    : IRepository<TAggregate>
    where TContext : DbContext
    where TAggregate : AggregateRootBase
{
    /// <inheritdoc />
    public async Task<TAggregate?> GetAsync(EntityId id, CancellationToken cancellationToken = default)
        => await context.Set<TAggregate>().FindAsync(new object?[] { id }, cancellationToken);

    /// <inheritdoc />
    public void Add(TAggregate aggregate) => context.Set<TAggregate>().Add(aggregate);

    /// <inheritdoc />
    public void Remove(TAggregate aggregate) => context.Set<TAggregate>().Remove(aggregate);
}

/// <summary>DI arity-1 adapter for open-generic DI registration:
/// Microsoft DI requires equal generic arity between an open service
/// (<see cref="IRepository{T}"/> arity 1) and its implementation, so
/// <c>EfRepository&lt;TContext, TAggregate&gt;</c> (arity 2) cannot be
/// registered for <c>IRepository&lt;&gt;</c> directly. Register this type
/// instead; it takes the scoped <see cref="DbContext"/> (forwarded to
/// <c>TContext</c> by <c>AddDddEntityFramework</c>) and delegates everything
/// to the two-parameter implementation.</summary>
/// <typeparam name="TAggregate">The aggregate root type.</typeparam>
public sealed class EfRepository<TAggregate>(DbContext context)
    : EfRepository<DbContext, TAggregate>(context)
    where TAggregate : AggregateRootBase
{
}

