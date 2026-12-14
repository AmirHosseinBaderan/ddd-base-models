using System.Data;
using DDD.BaseModels;
using DDD.BaseModels.Application;
using DDD.BaseModels.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Test.Events;
using Test.Infrastructure;
using Xunit;

namespace Test.Application;

/// <summary>Transient test exception the fail-once strategy retries on.</summary>
public sealed class TestTransientException : Exception
{
    public TestTransientException() : base("transient test failure") { }
}

/// <summary>Test-only execution strategy: runs the operation, retries once on
/// <see cref="TestTransientException"/>. Installed via ReplaceService.</summary>
public sealed class FailOnceExecutionStrategy : IExecutionStrategy
{
    public static int OperationCalls;

    public static void Reset() => OperationCalls = 0;

    public bool RetriesOnFailure => true;

    public TResult Execute<TState, TResult>(TState state,
        Func<DbContext, TState, TResult> operation,
        Func<DbContext, TState, ExecutionResult<TResult>>? verifySucceeded)
    {
        // EF 10 routes EnsureCreated DDL through the sync strategy path.
        OperationCalls++;
        try
        {
            return operation(null!, state);
        }
        catch (TestTransientException) when (!_retried)
        {
            _retried = true;
            OperationCalls++;
            return operation(null!, state);
        }
    }

    private bool _retried;

    public async Task<TResult> ExecuteAsync<TState, TResult>(TState state,
        Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
        Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
        CancellationToken cancellationToken = default)
    {
        OperationCalls++;
        try
        {
            return await operation(null!, state, cancellationToken);
        }
        catch (TestTransientException) when (!_retried)
        {
            // Retry on the first transient failure only. (EF may also route
            // BeginTransaction through this strategy, so OperationCalls is
            // not a reliable attempt counter — the instance flag is.)
            _retried = true;
            OperationCalls++;
            return await operation(null!, state, cancellationToken);
        }
    }
}

/// <summary>Factory EF uses to create execution strategies (replacing the
/// IExecutionStrategy service alone has no effect on CreateExecutionStrategy).</summary>
public sealed class FailOnceExecutionStrategyFactory : IExecutionStrategyFactory
{
    public IExecutionStrategy Create() => new FailOnceExecutionStrategy();
}

/// <summary>Phase 2.3 tests for EfTransactionRunner (SQLite in-memory).</summary>
public class EfTransactionRunnerTests
{
    private static (EfTransactionRunner<TestDbContext> Runner, EfUnitOfWork<TestDbContext> Uow)
        CreateRunner(TestDb db)
    {
        var uow = new EfUnitOfWork<TestDbContext>(
            db.Context, new DomainEventDispatcher(DbHelper.CreateDispatcherProvider()));
        return (new EfTransactionRunner<TestDbContext>(db.Context, uow), uow);
    }

    [Fact]
    public async Task Execute_CommitsEverything_AndDispatchesAfterCommit()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var (runner, _) = CreateRunner(db);

        var result = await runner.ExecuteAsync(_ =>
        {
            var sample = new Sample { Name = "a" };
            sample.Raise(new SampleEvent { SampleId = sample.Id });
            db.Context.Samples.Add(sample);
            return Task.FromResult(Result<Guid>.Success(sample.Id.Value));
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
        Assert.Equal(1, SampleEventHandler.CallCount);
        Assert.Null(db.Context.Database.CurrentTransaction);
    }

    [Fact]
    public async Task Execute_Exception_RollsBackClearsTracker_AndLaterSaveWritesNothing()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var (runner, uow) = CreateRunner(db);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await runner.ExecuteAsync<Result>(_ =>
            {
                var sample = new Sample { Name = "a" };
                sample.Raise(new SampleEvent { SampleId = sample.Id });
                db.Context.Samples.Add(sample);
                throw new InvalidOperationException("work boom");
            }));

        Assert.Equal(0, await db.Context.Samples.CountAsync());
        Assert.Equal(0, SampleEventHandler.CallCount);
        Assert.Empty(db.Context.ChangeTracker.Entries());
        Assert.Null(db.Context.Database.CurrentTransaction);

        await uow.SaveChangesAsync();
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task Execute_FailedResult_RollsBackAndClearsTracker()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var (runner, uow) = CreateRunner(db);

        var result = await runner.ExecuteAsync(_ =>
        {
            var sample = new Sample { Name = "a" };
            sample.Raise(new SampleEvent { SampleId = sample.Id });
            db.Context.Samples.Add(sample);
            return Task.FromResult(Result.Failure(Error.Validation("Bad", "Nope.")));
        });

        Assert.False(result.IsSuccess);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
        Assert.Equal(0, SampleEventHandler.CallCount);
        Assert.Empty(db.Context.ChangeTracker.Entries());

        await uow.SaveChangesAsync();
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task Execute_SaveFailure_RollsBackAndClearsTracker()
    {
        await using var db = DbHelper.CreateDb();
        var (runner, _) = CreateRunner(db);

        await Assert.ThrowsAsync<DbUpdateException>(async () =>
            await runner.ExecuteAsync(_ =>
            {
                db.Context.Samples.Add(new Sample { Name = null! });
                return Task.FromResult(Result.Success());
            }));

        Assert.Equal(0, await db.Context.Samples.CountAsync());
        Assert.Empty(db.Context.ChangeTracker.Entries());
        Assert.Null(db.Context.Database.CurrentTransaction);
    }

    [Fact]
    public async Task Execute_JoinExistingTransaction_DoesNotCommitOrDispatch()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var (runner, uow) = CreateRunner(db);

        await using var outerTx = await db.Context.Database.BeginTransactionAsync();
        var sample = new Sample { Name = "joined" };
        sample.Raise(new SampleEvent { SampleId = sample.Id });

        var result = await runner.ExecuteAsync(async _ =>
        {
            db.Context.Samples.Add(sample);
            await uow.SaveChangesAsync(); // work's own save, inside the outer tx
            return Result.Success();
        });

        Assert.True(result.IsSuccess);
        Assert.NotNull(db.Context.Database.CurrentTransaction); // still outer-owned
        Assert.Equal(0, SampleEventHandler.CallCount);

        await outerTx.RollbackAsync();
        Assert.Equal(0, await db.Context.Samples.CountAsync());
        Assert.Equal(0, SampleEventHandler.CallCount);
    }

    [Fact]
    public async Task Execute_EmptyWork_Succeeds()
    {
        await using var db = DbHelper.CreateDb();
        var (runner, _) = CreateRunner(db);

        var result = await runner.ExecuteAsync(_ => Task.FromResult(Result.Success()));

        Assert.True(result.IsSuccess);
        Assert.Null(db.Context.Database.CurrentTransaction);
    }

    [Fact]
    public async Task Execute_CancelledToken_PropagatesAndRollsBack()
    {
        await using var db = DbHelper.CreateDb();
        var (runner, _) = CreateRunner(db);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await runner.ExecuteAsync(_ =>
            {
                db.Context.Samples.Add(new Sample { Name = "a" });
                return Task.FromResult(Result.Success());
            }, cancellationToken: cts.Token));

        Assert.Equal(0, await db.Context.Samples.CountAsync());
        Assert.Null(db.Context.Database.CurrentTransaction);
    }

    [Fact]
    public async Task Execute_IsolationLevelOption_IsAcceptedByProvider()
    {
        // EF Core's SQLite transaction exposes no IsolationLevel getter, so
        // passthrough is verified by the runner accepting the option and
        // running inside a transaction (the option reaches
        // BeginTransactionAsync(IsolationLevel, ct) in the implementation).
        await using var db = DbHelper.CreateDb();
        var (runner, _) = CreateRunner(db);
        var observedTransaction = false;

        var result = await runner.ExecuteAsync(
            _ =>
            {
                observedTransaction = db.Context.Database.CurrentTransaction is not null;
                return Task.FromResult(Result.Success());
            },
            new TransactionOptions { IsolationLevel = IsolationLevel.Serializable });

        Assert.True(result.IsSuccess);
        Assert.True(observedTransaction);
    }

    [Fact]
    public async Task Execute_RetriesEntireUnitOnce_PersistsOnce_DispatchesOnce()
    {
        SampleEventHandler.Reset();
        FailOnceExecutionStrategy.Reset();
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        try
        {
            var options = new DbContextOptionsBuilder<TestDbContext>()
                .UseSqlite(connection)
                .ReplaceService<IExecutionStrategyFactory, FailOnceExecutionStrategyFactory>()
                .Options;
            var context = new TestDbContext(options);
            context.Database.EnsureCreated();
            var uow = new EfUnitOfWork<TestDbContext>(
                context, new DomainEventDispatcher(DbHelper.CreateDispatcherProvider()));
            Assert.IsType<FailOnceExecutionStrategy>(context.Database.CreateExecutionStrategy());
            ITransactionRunner runner = new EfTransactionRunner<TestDbContext>(context, uow);

            var attempts = 0;
            var result = await runner.ExecuteAsync(_ =>
            {
                attempts++;
                var threadGate = attempts;
                var sample = new Sample { Name = "retry" };
                sample.Raise(new SampleEvent { SampleId = sample.Id });
                context.Samples.Add(sample);
                if (threadGate == 1)
                    throw new TestTransientException();

                return Task.FromResult(Result<Guid>.Success(sample.Id.Value));
            });

            Assert.True(result.IsSuccess);
            Assert.Equal(2, attempts);
            Assert.True(FailOnceExecutionStrategy.OperationCalls >= 2);
            Assert.Equal(1, await context.Samples.CountAsync());
            Assert.Equal(1, SampleEventHandler.CallCount);
            Assert.Null(context.Database.CurrentTransaction);

            await context.DisposeAsync();
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }
}
