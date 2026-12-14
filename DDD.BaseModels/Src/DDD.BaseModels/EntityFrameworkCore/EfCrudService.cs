using DDD.BaseModels.Application;
using Microsoft.EntityFrameworkCore;

namespace DDD.BaseModels.EntityFrameworkCore;

/// <summary>EF Core <see cref="ICrudService{TEntity}"/> over a scoped
/// <typeparamref name="TContext"/>. Every method saves through the paired
/// <see cref="IUnitOfWork"/> (so event dispatch rules apply). Only
/// <see cref="DbUpdateConcurrencyException"/> maps to
/// <see cref="ErrorKind.Conflict"/>; all other <see cref="DbUpdateException"/>s
/// (unique-constraint violations included) and cancellation propagate.</summary>
/// <typeparam name="TContext">The consumer's DbContext type.</typeparam>
/// <typeparam name="TEntity">The entity type.</typeparam>
public class EfCrudService<TContext, TEntity>(TContext context, IUnitOfWork unitOfWork)
    : ICrudService<TEntity>
    where TContext : DbContext
    where TEntity : BaseEntity
{
    private DbSet<TEntity> Set => context.Set<TEntity>();

    /// <inheritdoc />
    public async Task<Result<TEntity>> AddAndSaveAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        Set.Add(entity);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<TEntity>.Success(entity);
    }

    /// <inheritdoc />
    public async Task<Result<int>> AddRangeAndSaveAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        var list = entities.ToList();
        Set.AddRange(list);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<int>.Success(list.Count);
    }

    /// <inheritdoc />
    public async Task<Result> UpdateAndSaveAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        if (context.Entry(entity).State == EntityState.Detached)
            throw new InvalidOperationException(
                $"Entity of type '{typeof(TEntity).Name}' with id '{entity.Id}' is not tracked by the current context. " +
                "Mutate a tracked instance, or use UpdateDetachedAndSaveAsync for a detached (full-row) update.");

        return await SaveWithConflictMappingAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result> UpdateDetachedAndSaveAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        // Full-row overwrite: attach and mark modified. A present
        // IHasConcurrencyToken participates: EF uses the entity's current
        // token value as the original value for the WHERE clause.
        Set.Update(entity);
        return await SaveWithConflictMappingAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<int>> DeleteAndSaveAsync(EntityId id, CancellationToken cancellationToken = default)
    {
        var entity = await Set.FindAsync(new object?[] { id }, cancellationToken);
        if (entity is null)
            return Result<int>.Failure(Error.NotFound(
                $"{typeof(TEntity).Name}.NotFound", $"{typeof(TEntity).Name} '{id}' was not found."));

        Set.Remove(entity);
        var saved = await SaveWithConflictMappingAsync(cancellationToken);
        return saved.IsSuccess ? Result<int>.Success(1) : Result<int>.Failure(saved.Error!);
    }

    /// <inheritdoc />
    public async Task<Result<int>> DeleteAndSaveAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        Set.Remove(entity);
        var saved = await SaveWithConflictMappingAsync(cancellationToken);
        return saved.IsSuccess ? Result<int>.Success(1) : Result<int>.Failure(saved.Error!);
    }

    /// <inheritdoc />
    public async Task<Result<int>> DeleteRangeAndSaveAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        var list = entities.ToList();
        Set.RemoveRange(list);
        var saved = await SaveWithConflictMappingAsync(cancellationToken);
        return saved.IsSuccess ? Result<int>.Success(list.Count) : Result<int>.Failure(saved.Error!);
    }

    private async Task<Result> SaveWithConflictMappingAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(Error.Conflict(
                $"{typeof(TEntity).Name}.ConcurrencyConflict",
                $"{typeof(TEntity).Name} was changed by another user; reload and retry."));
        }
    }
}

/// <summary>DI arity-1 adapter for open-generic registration, mirroring
/// <see cref="EfRepository{TAggregate}"/>: register this type for
/// <c>ICrudService&lt;&gt;</c> (see the two-parameter EfCrudService
/// for the full contract).</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
public sealed class EfCrudService<TEntity>(DbContext context, IUnitOfWork unitOfWork)
    : EfCrudService<DbContext, TEntity>(context, unitOfWork)
    where TEntity : BaseEntity
{
}

