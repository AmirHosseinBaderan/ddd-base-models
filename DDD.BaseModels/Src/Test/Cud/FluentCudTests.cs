using System.Data;
using DDD.BaseModels;
using DDD.BaseModels.Service;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Test.Infrastructure;
using Xunit;

#pragma warning disable CS0618, DDDOBS001, DDDOBS002, DDDOBS003 // Legacy 1.x APIs under regression test until their 2.0 deletion; scoped to this file only.

namespace Test.Cud;

/// <summary>Holds a FluentCud backed by an in-memory SQLite database and a dispatcher with the test handler.</summary>
public sealed class FluentFixture : IAsyncDisposable
{
    internal FluentCud<TestDbContext, Sample> Fluent { get; }
    public TestDbContext Context { get; }
    private readonly TestDb _db;
    private readonly ServiceProvider _provider;

    public FluentFixture()
    {
        _db = DbHelper.CreateDb();
        Context = _db.Context;
        var cud = new BaseCud<TestDbContext, Sample>(Context,
            NullLogger<IBaseCud<TestDbContext, Sample>>.Instance);
        _provider = DbHelper.CreateDispatcherProvider();
        var dispatcher = _provider.GetRequiredService<IDomainEventDispatcher>();
        Fluent = new FluentCud<TestDbContext, Sample>(cud, dispatcher);
    }

    public async ValueTask DisposeAsync()
    {
        await _db.DisposeAsync();
        await _provider.DisposeAsync();
    }
}

public class FluentCudTests
{
    [Fact]
    public async Task AddAsync_DispatchEvent_ConditionTrue_DispatchesTrueEvent()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();

        var ok = await fixture.Fluent.AddAsync(new Sample { Name = "a", Value = 1 })
            .DispatchEvent(true, () => new SampleEvent(), () => new SampleEvent());

        Assert.True(ok);
        Assert.Equal(1, SampleEventHandler.CallCount);
        Assert.Equal(1, await fixture.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task AddAsync_DispatchEvent_ConditionFalse_DispatchesFalseEvent()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();

        var ok = await fixture.Fluent.AddAsync(new Sample { Name = "a", Value = 1 })
            .DispatchEvent(false, () => new SampleEvent(), () => new SampleEvent());

        Assert.True(ok);
        Assert.Equal(1, SampleEventHandler.CallCount);
    }

    [Fact]
    public async Task AddAsync_DispatchEventIf_OnlyWhenConditionTrue()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();

        await fixture.Fluent.AddAsync(new Sample { Name = "a" }).DispatchEventIf(false, () => new SampleEvent());
        Assert.Equal(0, SampleEventHandler.CallCount);

        await fixture.Fluent.AddAsync(new Sample { Name = "b" }).DispatchEventIf(true, () => new SampleEvent());
        Assert.Equal(1, SampleEventHandler.CallCount);
    }

    [Fact]
    public async Task AddAsync_DispatchEvent_OnSuccess()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();

        await fixture.Fluent.AddAsync(new Sample { Name = "a" }).DispatchEvent(() => new SampleEvent());

        Assert.Equal(1, SampleEventHandler.CallCount);
    }

    [Fact]
    public async Task AddAsync_DispatchEvent_OnResult_ReceivesSuccess()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();

        await fixture.Fluent.AddAsync(new Sample { Name = "a" })
            .DispatchEvent(success => new SampleEvent { SampleId = success ? EntityId.CreateUniqueId() : null });

        Assert.Equal(1, SampleEventHandler.CallCount);
        Assert.NotNull(SampleEventHandler.LastEvent);
    }

    [Fact]
    public async Task Transactional_BeginAddCommit_PersistsAndDispatches()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();

        await fixture.Fluent.BeginTransactionAsync();
        await fixture.Fluent.AddAsync(new Sample { Name = "a", Value = 1 })
            .DispatchEvent(() => new SampleEvent());
        var committed = await fixture.Fluent.CommitAsync();

        Assert.True(committed);
        Assert.Equal(1, await fixture.Context.Samples.CountAsync());
        Assert.Equal(1, SampleEventHandler.CallCount);
    }

    [Fact]
    public async Task Transactional_Rollback_DiscardsChanges()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();

        await fixture.Fluent.BeginTransactionAsync();
        await fixture.Fluent.AddAsync(new Sample { Name = "a" }).DispatchEvent(() => new SampleEvent());
        await fixture.Fluent.RollbackAsync();

        Assert.Equal(0, await fixture.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task IsInTransaction_ReflectsUnderlyingCudState()
    {
        await using var fixture = new FluentFixture();

        Assert.False(fixture.Fluent.IsInTransaction);

        await fixture.Fluent.BeginTransactionAsync();
        Assert.True(fixture.Fluent.IsInTransaction);

        await fixture.Fluent.CommitAsync();
        Assert.False(fixture.Fluent.IsInTransaction);
    }

    [Fact]
    public async Task BeginTransactionAsync_WithOptions_BeginsWithIsolationLevel()
    {
        await using var fixture = new FluentFixture();

        var began = await fixture.Fluent.BeginTransactionAsync(
            new CudTransactionOptions { IsolationLevel = IsolationLevel.Serializable });
        await fixture.Fluent.AddAsync(new Sample { Name = "a", Value = 1 });
        var committed = await fixture.Fluent.CommitAsync();

        Assert.True(began);
        Assert.True(committed);
        Assert.Equal(1, await fixture.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_CommitsAddsAndDispatchesEvents()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();

        var ok = await fixture.Fluent.ExecuteInTransactionAsync(async () =>
        {
            await fixture.Fluent.AddAsync(new Sample { Name = "a", Value = 1 })
                .DispatchEvent(() => new SampleEvent());
            await fixture.Fluent.AddAsync(new Sample { Name = "b", Value = 2 });
            return true;
        });

        Assert.True(ok);
        Assert.False(fixture.Fluent.IsInTransaction);
        Assert.Equal(2, await fixture.Context.Samples.CountAsync());
        Assert.Equal(1, SampleEventHandler.CallCount);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WorkFalse_RollsBackAdds()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();

        var ok = await fixture.Fluent.ExecuteInTransactionAsync(async () =>
        {
            await fixture.Fluent.AddAsync(new Sample { Name = "a", Value = 1 });
            return false;
        });

        Assert.False(ok);
        Assert.False(fixture.Fluent.IsInTransaction);
        Assert.Equal(0, await fixture.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WorkThrows_RollsBackAddsAndRethrows()
    {
        await using var fixture = new FluentFixture();

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Fluent.ExecuteInTransactionAsync(async () =>
        {
            await fixture.Fluent.AddAsync(new Sample { Name = "a", Value = 1 });
            throw new InvalidOperationException("boom");
        }));

        Assert.False(fixture.Fluent.IsInTransaction);
        Assert.Equal(0, await fixture.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_Generic_ReturnsResultAndCommits()
    {
        await using var fixture = new FluentFixture();

        var result = await fixture.Fluent.ExecuteInTransactionAsync(async () =>
        {
            await fixture.Fluent.AddAsync(new Sample { Name = "a", Value = 1 });
            return "done";
        });

        Assert.Equal("done", result);
        Assert.Equal(1, await fixture.Context.Samples.CountAsync());
    }

    // Regression (Phase 0 bug 2): cancellation propagates through the
    // fluent wrapper and success-only dispatchers do not fire.
    [Fact]
    public async Task AddAsync_CancelledToken_ThrowsAndDoesNotDispatch()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await fixture.Fluent.AddAsync(new Sample { Name = "a" }, cts.Token)
                .DispatchEvent(() => new SampleEvent()));

        Assert.Equal(0, SampleEventHandler.CallCount);
    }
    // Regression (Phase 0 bug 3): disposing the fluent wrapper must not
    // dispose the shared DbContext either.
    [Fact]
    public async Task DisposeAsync_DoesNotDisposeContext()
    {
        await using var fixture = new FluentFixture();

        await fixture.Fluent.DisposeAsync();

        Assert.Equal(0, await fixture.Context.Samples.CountAsync());
    }

    // Typed-key overload (Phase 0): fluent delete by EntityId.
    [Fact]
    public async Task DeleteAsync_ByEntityId_RemovesAndDispatches()
    {
        SampleEventHandler.Reset();
        await using var fixture = new FluentFixture();
        var entity = new Sample { Name = "a", Value = 1 };
        await fixture.Fluent.AddAsync(entity);
        EntityId id = entity.Id;

        var ok = await fixture.Fluent.DeleteAsync(id)
            .DispatchEvent(() => new SampleEvent());

        Assert.True(ok);
        Assert.Equal(0, await fixture.Context.Samples.CountAsync());
        Assert.Equal(1, SampleEventHandler.CallCount);
    }

}
#pragma warning restore CS0618, DDDOBS001, DDDOBS002, DDDOBS003
