using DDD.BaseModels.Application;
using Microsoft.EntityFrameworkCore;

namespace DDD.BaseModels.EntityFrameworkCore;

/// <summary>EF Core <see cref="IRepository{TAggregate}"/> over a scoped
/// <typeparamref name="TContext"/>. Reads go through <c>FindAsync</c> (tracker
/// first, then database); <see cref="Add"/>/<see cref="Remove"/> only change
/// tracking — this type never saves. Persist via <see cref="IUnitOfWork"/>.</summary>
/// <typeparam name="TContext">The consumer's DbContext type.</typeparam>
/// <typeparam name="TAggregate">The aggregate root type.</typeparam>
public sealed class EfRepository<TContext, TAggregate>(TContext context)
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
