using DDD.BaseModels.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DDD.BaseModels.EntityFrameworkCore;

/// <summary>EF Core <see cref="ITransactionRunner"/> over a scoped
/// <typeparamref name="TContext"/>. Binding rules (from
/// <see cref="ITransactionRunner"/>): an already-active transaction is joined
/// and run directly (no strategy, no commit, no dispatch); otherwise the
/// whole unit — clear tracker/snapshot, begin, work, save, commit — runs
/// inside ONE execution-strategy call, with tracker+snapshot clearing on
/// failure/retry, rollback on throw or failed <see cref="Result"/>, and event
/// dispatch strictly after the strategy call returns. Requires the paired
/// <see cref="EfUnitOfWork{TContext}"/> instance (registered together by
/// <c>AddDddEntityFramework</c>) so the pending-event queue is shared.</summary>
/// <typeparam name="TContext">The consumer's DbContext type.</typeparam>
public sealed class EfTransactionRunner<TContext>(TContext context, IUnitOfWork unitOfWork)
    : ITransactionRunner
    where TContext : DbContext
{
    private EfUnitOfWork<TContext> UnitOfWork =>
        unitOfWork as EfUnitOfWork<TContext>
        ?? throw new InvalidOperationException(
            $"{nameof(EfTransactionRunner<TContext>)} requires the paired " +
            $"{nameof(EfUnitOfWork<TContext>)} instance (register both via AddDddEntityFramework).");

    /// <inheritdoc />
    public async Task<Result> ExecuteAsync(
        Func<CancellationToken, Task<Result>> work,
        TransactionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var outer = await ExecuteCoreAsync(async ct =>
        {
            var inner = await work(ct);
            return inner.IsSuccess
                ? Result<Result>.Success(inner)
                : Result<Result>.Failure(inner.Error!);
        }, options, cancellationToken);

        return outer.IsSuccess ? outer.Value! : Result.Failure(outer.Error!);
    }

    /// <inheritdoc />
    public Task<Result<T>> ExecuteAsync<T>(
        Func<CancellationToken, Task<Result<T>>> work,
        TransactionOptions? options = null,
        CancellationToken cancellationToken = default)
        => ExecuteCoreAsync(work, options, cancellationToken);

    private async Task<Result<T>> ExecuteCoreAsync<T>(
        Func<CancellationToken, Task<Result<T>>> work,
        TransactionOptions? options,
        CancellationToken cancellationToken)
    {
        // Join mode: an outer owner holds the transaction. Run directly —
        // never save implicitly beyond the work itself, never commit, never
        // dispatch, never touch the tracker.
        if (context.Database.CurrentTransaction is not null)
            return await work(cancellationToken);

        var strategy = context.Database.CreateExecutionStrategy();
        Result<T>? result = null;

        await strategy.ExecuteAsync(async () =>
        {
            // Attempt start (also covers every retry): clean slate.
            context.ChangeTracker.Clear();
            UnitOfWork.DiscardPendingEvents();

            await using var transaction = options?.IsolationLevel is { } isolationLevel
                ? await context.Database.BeginTransactionAsync(isolationLevel, cancellationToken)
                : await context.Database.BeginTransactionAsync(cancellationToken);

            try
            {
                result = await work(cancellationToken);

                if (!result.IsSuccess)
                {
                    await RollbackQuietlyAsync(transaction);
                    context.ChangeTracker.Clear();
                    UnitOfWork.DiscardPendingEvents();
                    return;
                }

                await UnitOfWork.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                await RollbackQuietlyAsync(transaction);
                context.ChangeTracker.Clear();
                UnitOfWork.DiscardPendingEvents();
                throw;
            }
        });

        if (result is null)
            throw new InvalidOperationException("The transaction runner completed without a result.");

        if (!result.IsSuccess)
            return result;

        // Strictly after the strategy returns (outside every attempt): retries
        // can never dispatch twice. Draining the queue dispatches post-commit.
        await UnitOfWork.DispatchPendingEventsAsync(cancellationToken);
        return result;
    }

    private static async Task RollbackQuietlyAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // Disposal (await using) still attempted by the caller scope; never
            // mask the original error (incl. cancellation) from a broken rollback.
        }
    }
}
