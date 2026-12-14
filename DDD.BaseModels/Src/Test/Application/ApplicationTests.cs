using DDD.BaseModels;
using DDD.BaseModels.Application;
using Test.Infrastructure;
using Xunit;

namespace Test.Application;

/// <summary>Hand-written fakes proving the Phase 1 application abstractions
/// are usable with no EF Core anywhere in sight.</summary>
public sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveCalls;
    public int DispatchCalls;

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCalls++;
        return Task.CompletedTask;
    }

    public Task DispatchPendingEventsAsync(CancellationToken cancellationToken = default)
    {
        DispatchCalls++;
        return Task.CompletedTask;
    }
}

public sealed class FakeRepository<TAggregate> : IRepository<TAggregate>
    where TAggregate : AggregateRootBase
{
    private readonly Dictionary<EntityId, TAggregate> _store = [];

    public void Add(TAggregate aggregate) => _store[aggregate.Id] = aggregate;

    public Task<TAggregate?> GetAsync(EntityId id, CancellationToken cancellationToken = default)
        => Task.FromResult(_store.TryGetValue(id, out var found) ? found : null);

    public void Remove(TAggregate aggregate) => _store.Remove(aggregate.Id);
}

public sealed class FakeCrudService<TEntity> : ICrudService<TEntity>
    where TEntity : BaseEntity
{
    private readonly List<TEntity> _items = [];

    public Task<Result<TEntity>> AddAndSaveAsync(TEntity entity, CancellationToken ct = default)
    {
        _items.Add(entity);
        return Task.FromResult(Result<TEntity>.Success(entity));
    }

    public Task<Result<int>> AddRangeAndSaveAsync(IEnumerable<TEntity> entities, CancellationToken ct = default)
    {
        var list = entities.ToList();
        _items.AddRange(list);
        return Task.FromResult(Result<int>.Success(list.Count));
    }

    public Task<Result> UpdateAndSaveAsync(TEntity entity, CancellationToken ct = default)
        => Task.FromResult(_items.Contains(entity)
            ? Result.Success()
            : Result.Failure(Error.NotFound("Entity.NotFound", "Missing.")));

    public Task<Result> UpdateDetachedAndSaveAsync(TEntity entity, CancellationToken ct = default)
        => Task.FromResult(Result.Success());

    public Task<Result<int>> DeleteAndSaveAsync(EntityId id, CancellationToken ct = default)
    {
        var found = _items.Find(e => e.Id == id);
        if (found is null)
            return Task.FromResult(Result<int>.Failure(Error.NotFound("Entity.NotFound", "Missing.")));

        _items.Remove(found);
        return Task.FromResult(Result<int>.Success(1));
    }

    public Task<Result<int>> DeleteAndSaveAsync(TEntity entity, CancellationToken ct = default)
    {
        var removed = _items.Remove(entity);
        return Task.FromResult(removed
            ? Result<int>.Success(1)
            : Result<int>.Failure(Error.NotFound("Entity.NotFound", "Missing.")));
    }

    public Task<Result<int>> DeleteRangeAndSaveAsync(IEnumerable<TEntity> entities, CancellationToken ct = default)
    {
        var count = 0;
        foreach (var entity in entities)
            if (_items.Remove(entity))
                count++;

        return Task.FromResult(Result<int>.Success(count));
    }
}

public sealed class FakeTransactionRunner : ITransactionRunner
{
    public TransactionOptions? LastOptions;

    public async Task<Result> ExecuteAsync(
        Func<CancellationToken, Task<Result>> work,
        TransactionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        LastOptions = options;
        return await work(cancellationToken);
    }

    public async Task<Result<T>> ExecuteAsync<T>(
        Func<CancellationToken, Task<Result<T>>> work,
        TransactionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        LastOptions = options;
        return await work(cancellationToken);
    }
}

/// <summary>Interface-usability tests over the fakes above.</summary>
public class ApplicationAbstractionTests
{
    [Fact]
    public async Task Repository_AddGetRemove_RoundTripsWithoutEf()
    {
        IRepository<Sample> repository = new FakeRepository<Sample>();
        var sample = new Sample { Name = "a" };
        repository.Add(sample);

        Assert.Same(sample, await repository.GetAsync(sample.Id));
        Assert.Null(await repository.GetAsync(EntityId.CreateUniqueId()));

        repository.Remove(sample);
        Assert.Null(await repository.GetAsync(sample.Id));
    }

    [Fact]
    public async Task CrudService_AddAndDelete_RoundTrips()
    {
        ICrudService<Sample> crud = new FakeCrudService<Sample>();
        var sample = new Sample { Name = "a" };

        var added = await crud.AddAndSaveAsync(sample);
        Assert.True(added.IsSuccess);
        Assert.Same(sample, added.Value);

        var deleted = await crud.DeleteAndSaveAsync(sample.Id);
        Assert.True(deleted.IsSuccess);
        Assert.Equal(1, deleted.Value);
    }

    [Fact]
    public async Task CrudService_DeleteMissing_ReturnsNotFound()
    {
        ICrudService<Sample> crud = new FakeCrudService<Sample>();

        var deleted = await crud.DeleteAndSaveAsync(EntityId.CreateUniqueId());

        Assert.False(deleted.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, deleted.Error!.Kind);
    }

    [Fact]
    public async Task TransactionRunner_ExecutesWorkAndPassesResultThrough()
    {
        ITransactionRunner runner = new FakeTransactionRunner();
        var options = new TransactionOptions();
        var ran = false;

        var result = await runner.ExecuteAsync(async _ =>
        {
            ran = true;
            await Task.Yield();
            return Result<int>.Success(7);
        }, options);

        Assert.True(ran);
        Assert.True(result.IsSuccess);
        Assert.Equal(7, result.Value);
        Assert.Same(options, ((FakeTransactionRunner)runner).LastOptions);
    }

    [Fact]
    public async Task TransactionRunner_FailedResult_PassesThrough()
    {
        ITransactionRunner runner = new FakeTransactionRunner();
        var failure = Result.Failure(Error.Validation("Bad", "Nope."));

        var result = await runner.ExecuteAsync(_ => Task.FromResult(failure));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Fact]
    public async Task UnitOfWork_SaveAndDispatch_RecordCalls()
    {
        IUnitOfWork unitOfWork = new FakeUnitOfWork();

        await unitOfWork.SaveChangesAsync();
        await unitOfWork.DispatchPendingEventsAsync();

        var fake = (FakeUnitOfWork)unitOfWork;
        Assert.Equal(1, fake.SaveCalls);
        Assert.Equal(1, fake.DispatchCalls);
    }
}
