using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace DDD.BaseModels.Service;

#pragma warning disable CS0618, DDDOBS001, DDDOBS002, DDDOBS003 // Legacy 1.x implementation retained unchanged until its 2.0 deletion (Phase 3 obsolete attributes); scoped to this file only.
internal class BaseCud<TContext, TEntity>(TContext context, ILogger<IBaseCud<TContext, TEntity>> logger)
    : IBaseCud<TContext, TEntity> where TEntity : BaseEntity where TContext : DbContext
{
    private readonly DbSet<TEntity> _dbSet = context.Set<TEntity>();

    private IDbContextTransaction? _transaction;
    private bool _autoSave = true;

    public Task<bool> DeleteAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
        => DeleteAsync(_dbSet, entities, cancellationToken);

    public Task<bool> DeleteAsync(TEntity? entity, CancellationToken cancellationToken = default)
        => DeleteAsync(_dbSet, entity, cancellationToken);

    public Task<bool> DeleteAsync(Expression<Func<TEntity, bool>> where,
        CancellationToken cancellationToken = default)
        => DeleteAsync(_dbSet, where, cancellationToken);

    public Task<bool> DeleteAsync(object id, CancellationToken cancellationToken = default)
        => DeleteAsync(_dbSet, id, cancellationToken);

    public Task<bool> DeleteAsync(EntityId id, CancellationToken cancellationToken = default)
        => DeleteAsync(_dbSet, (object)id, cancellationToken);

    public bool IsInTransaction => _transaction is not null;

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        // Deliberately do not dispose the injected DbContext: this service
        // did not create it (the DI scope owns it), and other services
        // sharing the scope may still be using it.
    }

    public Task<bool> InsertAsync(TEntity entity, CancellationToken cancellationToken = default)
        => InsertAsync(_dbSet, entity, cancellationToken);

    public Task<bool> InsertAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
        => InsertAsync(_dbSet, entities, cancellationToken);

    public Task<bool> BeginTransactionAsync(CancellationToken cancellationToken = default)
        => BeginCoreAsync(null, cancellationToken);

    public Task<bool> BeginTransactionAsync(CudTransactionOptions? options,
        CancellationToken cancellationToken = default)
        => BeginCoreAsync(options, cancellationToken);

    private async Task<bool> BeginCoreAsync(CudTransactionOptions? options,
        CancellationToken cancellationToken)
    {
        if (_transaction is not null)
            return true;

        _transaction = options?.IsolationLevel is { } isolationLevel
            ? await context.Database.BeginTransactionAsync(isolationLevel, cancellationToken)
            : await context.Database.BeginTransactionAsync(cancellationToken);
        _autoSave = false;
        return true;
    }

    public async Task<bool> ExecuteInTransactionAsync(Func<Task<bool>> work,
        CudTransactionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        // Join an ambient transaction: the outer caller owns commit/rollback.
        if (_transaction is not null)
            return await work();

        await BeginCoreAsync(options, cancellationToken);
        try
        {
            if (!await work())
            {
                await RollbackAsync(CancellationToken.None);
                return false;
            }

            return await CommitAsync(cancellationToken);
        }
        catch
        {
            await TryRollbackAsync();
            throw;
        }
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> work,
        CudTransactionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        // Join an ambient transaction: the outer caller owns commit/rollback.
        if (_transaction is not null)
            return await work();

        await BeginCoreAsync(options, cancellationToken);
        try
        {
            var result = await work();
            if (!await CommitAsync(cancellationToken))
                throw new InvalidOperationException(
                    "The transaction could not be committed; all changes were rolled back.");
            return result;
        }
        catch
        {
            await TryRollbackAsync();
            throw;
        }
    }

    private async Task TryRollbackAsync()
    {
        try
        {
            await RollbackAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Rollback after a failed transactional operation also failed");
        }
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        // EF Core skips the token check when nothing is pending, so honor
        // cancellation explicitly even for a no-op save.
        cancellationToken.ThrowIfCancellationRequested();

        if (!_autoSave)
            return true;

        try
        {
            // Success means "no exception", not "rows > 0": an unchanged
            // save writes zero rows and must still report success.
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in SaveAsync");
            return false;
        }
    }

    public async Task<bool> CommitAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            // EF Core may skip the token check when nothing is pending and no
            // transaction commit is attempted, so honor cancellation explicitly.
            cancellationToken.ThrowIfCancellationRequested();
            // Same rule as SaveAsync: an empty but successful transaction
            // (0 rows written) commits and returns true.
            await context.SaveChangesAsync(cancellationToken);
            if (_transaction is not null)
            {
                await _transaction.CommitAsync(cancellationToken);
                await _transaction.DisposeAsync();
                _transaction = null;
            }

            _autoSave = true;
            return true;
        }
        catch (OperationCanceledException)
        {
            // Roll back with a fresh token: the caller's token is already
            // cancelled and must not be allowed to mask the original error.
            await TryRollbackAsync();
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in CommitAsync");
            await TryRollbackAsync();
            return false;
        }
    }

    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        var transaction = _transaction;
        _transaction = null;

        try
        {
            if (transaction is not null)
                await transaction.RollbackAsync(cancellationToken);
        }
        finally
        {
            // Always leave clean state behind, even when the rollback itself
            // throws (e.g. the caller's token was cancelled): dispose the
            // transaction and detach tracked entities so rolled-back changes
            // are not flushed by a later save.
            if (transaction is not null)
                await transaction.DisposeAsync();

            context.ChangeTracker.Clear();
            _autoSave = true;
        }
    }

    public Task<bool> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default)
        => UpdateAsync(_dbSet, entity, cancellationToken);

    public Task<bool> UpdateAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
        => UpdateAsync(_dbSet, entities, cancellationToken);

    public Task<bool> InsertAsync<TEntity1>(TEntity1 entity, CancellationToken cancellationToken = default)
        where TEntity1 : BaseEntity
    {
        var set = context.Set<TEntity1>();
        return InsertAsync(set, entity, cancellationToken);
    }

    public Task<bool> InsertAsync<TEntity1>(IEnumerable<TEntity1> entities,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        var set = context.Set<TEntity1>();
        return InsertAsync(set, entities, cancellationToken);
    }

    public Task<bool> UpdateAsync<TEntity1>(TEntity1 entity, CancellationToken cancellationToken = default)
        where TEntity1 : BaseEntity
    {
        var set = context.Set<TEntity1>();
        return UpdateAsync(set, entity, cancellationToken);
    }

    public Task<bool> UpdateAsync<TEntity1>(IEnumerable<TEntity1> entities,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        var set = context.Set<TEntity1>();
        return UpdateAsync(set, entities, cancellationToken);
    }

    public Task<bool> DeleteAsync<TEntity1>(object id, CancellationToken cancellationToken = default)
        where TEntity1 : BaseEntity
    {
        var set = context.Set<TEntity1>();
        return DeleteAsync(set, id, cancellationToken);
    }

    public Task<bool> DeleteAsync<TEntity1>(TEntity1 entity, CancellationToken cancellationToken = default)
        where TEntity1 : BaseEntity
    {
        var set = context.Set<TEntity1>();
        return DeleteAsync(set, entity, cancellationToken);
    }

    public Task<bool> DeleteAsync<TEntity1>(IEnumerable<TEntity1> entities,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        var set = context.Set<TEntity1>();
        return DeleteAsync(set, entities, cancellationToken);
    }

    public Task<bool> DeleteAsync<TEntity1>(Expression<Func<TEntity1, bool>> where,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        var set = context.Set<TEntity1>();
        return DeleteAsync(set, where, cancellationToken);
    }

    async Task<bool> InsertAsync<TEntity1>(DbSet<TEntity1> set, TEntity1 entity,
        CancellationToken cancellationToken = default)
        where TEntity1 : BaseEntity
    {
        try
        {
            await set.AddAsync(entity, cancellationToken);
            return await SaveAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in InsertAsync item");
            return false;
        }
    }

    async Task<bool> InsertAsync<TEntity1>(DbSet<TEntity1> set, IEnumerable<TEntity1> entities,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        try
        {
            await set.AddRangeAsync(entities, cancellationToken);
            return await SaveAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in InsertAsync list");
            return false;
        }
    }

    async Task<bool> UpdateAsync<TEntity1>(DbSet<TEntity1> set, TEntity1 entity,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        try
        {
            context.Entry(entity).State = EntityState.Modified;
            set.Update(entity);
            return await SaveAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in UpdateAsync item");
            return false;
        }
    }

    async Task<bool> UpdateAsync<TEntity1>(DbSet<TEntity1> set, IEnumerable<TEntity1> entities,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        try
        {
            set.UpdateRange(entities);
            return await SaveAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in UpdateAsync list");
            return false;
        }
    }

    async Task<bool> DeleteAsync<TEntity1>(DbSet<TEntity1> set, object id,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
        => await DeleteAsync(set, await set.FindAsync(new object?[] { id }, cancellationToken), cancellationToken);

    async Task<bool> DeleteAsync<TEntity1>(DbSet<TEntity1> set, TEntity1? entity,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        try
        {
            if (entity is not null)
                set.Remove(entity);
            return await SaveAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in DeleteAsync item");
            return false;
        }
    }

    async Task<bool> DeleteAsync<TEntity1>(DbSet<TEntity1> set, IEnumerable<TEntity1> entities,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        try
        {
            set.RemoveRange(entities);
            return await SaveAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in DeleteAsync list");
            return false;
        }
    }

    async Task<bool> DeleteAsync<TEntity1>(DbSet<TEntity1> set, Expression<Func<TEntity1, bool>> where,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
        => await DeleteAsync(set, await set.Where(where).ToListAsync(cancellationToken), cancellationToken);

    public async Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity, bool>> existExpression,
        Func<TResult> exist, Func<TEntity> create, Func<TEntity?, TResult> final,
        CancellationToken cancellationToken = default)
    {
        TEntity? entity = await _dbSet.FirstOrDefaultAsync(existExpression, cancellationToken);
        if (entity is not null)
            return exist();

        TEntity newEntity = create();
        return await InsertAsync(newEntity, cancellationToken)
            ? final(newEntity)
            : final(null);
    }

    public async Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity, bool>> existExpression,
        Func<TResult> exist, Func<TEntity> create, Func<TEntity?, Task<TResult>> final,
        CancellationToken cancellationToken = default)
    {
        TEntity? entity = await _dbSet.FirstOrDefaultAsync(existExpression, cancellationToken);
        if (entity is not null)
            return exist();

        TEntity newEntity = create();
        return await InsertAsync(newEntity, cancellationToken)
            ? await final(newEntity)
            : await final(null);
    }

    public async Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound,
        Func<TEntity?, Task<TResult>> final,
        Func<TEntity, TEntity> update, CancellationToken cancellationToken = default)
    {
        TEntity? entity = await _dbSet.FindAsync(new object?[] { id }, cancellationToken);
        if (entity is null)
            return notFound();

        TEntity updateEntity = update(entity);
        return await final(await UpdateAsync(updateEntity, cancellationToken)
            ? updateEntity
            : null);
    }

    public async Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound, Func<TEntity?, TResult> final,
        Func<TEntity, TEntity> update, CancellationToken cancellationToken = default)
    {
        TEntity? entity = await _dbSet.FindAsync(new object?[] { id }, cancellationToken);
        if (entity is null)
            return notFound();

        TEntity updateEntity = update(entity);
        return final(await UpdateAsync(updateEntity, cancellationToken)
            ? updateEntity
            : null);
    }

    public Task<TResult> UpdateAsync<TResult>(EntityId id, Func<TResult> notFound,
        Func<TEntity?, Task<TResult>> final,
        Func<TEntity, TEntity> update, CancellationToken cancellationToken = default)
        => UpdateAsync<TResult>((object)id, notFound, final, update, cancellationToken);

    public Task<TResult> UpdateAsync<TResult>(EntityId id, Func<TResult> notFound, Func<TEntity?, TResult> final,
        Func<TEntity, TEntity> update, CancellationToken cancellationToken = default)
        => UpdateAsync<TResult>((object)id, notFound, final, update, cancellationToken);
}
#pragma warning restore CS0618, DDDOBS001, DDDOBS002, DDDOBS003
