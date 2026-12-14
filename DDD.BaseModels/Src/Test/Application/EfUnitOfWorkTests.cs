using DDD.BaseModels;
using DDD.BaseModels.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Test.Events;
using Test.Infrastructure;
using Xunit;

namespace Test.Application;

/// <summary>Handler that fails until <see cref="Fail"/> is cleared (retry-drain tests).</summary>
public sealed class FlakySampleEventHandler : IDomainEventHandler<SampleEvent>
{
    public static bool Fail = true;
    public static int CallCount;

    public static void Reset()
    {
        Fail = true;
        CallCount = 0;
    }

    public Task HandleAsync(SampleEvent domainEvent, CancellationToken ct = default)
    {
        CallCount++;
        return Fail
            ? Task.FromException(new InvalidOperationException("flaky boom"))
            : Task.CompletedTask;
    }
}

/// <summary>Handler that raises a second event on the aggregate during dispatch
/// (aggregate passed via a static to keep DI registration trivial).</summary>
public sealed class RaisingSampleEventHandler : IDomainEventHandler<SampleEvent>
{
    public static int CallCount;
    public static Sample? Aggregate;

    public Task HandleAsync(SampleEvent domainEvent, CancellationToken ct = default)
    {
        CallCount++;
        if (CallCount == 1 && Aggregate is not null)
            Aggregate.Raise(new SampleEvent { SampleId = Aggregate.Id });

        return Task.CompletedTask;
    }
}

/// <summary>Phase 2.2 event-pipeline tests for EfUnitOfWork (SQLite in-memory).</summary>
public class EfUnitOfWorkTests
{
    private static EfUnitOfWork<TestDbContext> CreateUow(TestDb db, IServiceProvider? handlerProvider = null)
    {
        var dispatcher = new DomainEventDispatcher(handlerProvider ?? DbHelper.CreateDispatcherProvider());
        return new EfUnitOfWork<TestDbContext>(db.Context, dispatcher);
    }

    private static IServiceProvider CreateFlakyProvider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();
        services.AddScoped<IDomainEventHandler<SampleEvent>, FlakySampleEventHandler>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task SaveChanges_OutsideTransaction_DispatchesAndClears()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var uow = CreateUow(db);
        var sample = new Sample { Name = "a" };
        sample.Raise(new SampleEvent { SampleId = sample.Id });
        db.Context.Samples.Add(sample);

        await uow.SaveChangesAsync();

        Assert.Equal(1, SampleEventHandler.CallCount);
        Assert.Empty(sample.Events);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task SaveChanges_InsideTransaction_NeverDispatches_UntilAfterCommit()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var uow = CreateUow(db);
        var sample = new Sample { Name = "a" };
        sample.Raise(new SampleEvent { SampleId = sample.Id });
        db.Context.Samples.Add(sample);

        await using var tx = await db.Context.Database.BeginTransactionAsync();
        await uow.SaveChangesAsync();

        Assert.Equal(0, SampleEventHandler.CallCount);
        Assert.Single(sample.Events);

        await tx.CommitAsync();
        await uow.DispatchPendingEventsAsync();

        Assert.Equal(1, SampleEventHandler.CallCount);
        Assert.Empty(sample.Events);
    }

    [Fact]
    public async Task RepeatedInTransactionSaves_DoNotDuplicateEvents()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var uow = CreateUow(db);
        var sample = new Sample { Name = "a" };
        sample.Raise(new SampleEvent { SampleId = sample.Id });
        db.Context.Samples.Add(sample);

        await using var tx = await db.Context.Database.BeginTransactionAsync();
        await uow.SaveChangesAsync();
        sample.Name = "b";
        await uow.SaveChangesAsync();
        await tx.CommitAsync();
        await uow.DispatchPendingEventsAsync();

        Assert.Equal(1, SampleEventHandler.CallCount);
        Assert.Empty(sample.Events);
    }

    [Fact]
    public async Task DispatchPending_InsideTransaction_IsNoOp()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var uow = CreateUow(db);
        var sample = new Sample { Name = "a" };
        sample.Raise(new SampleEvent { SampleId = sample.Id });
        db.Context.Samples.Add(sample);

        await using var tx = await db.Context.Database.BeginTransactionAsync();
        await uow.SaveChangesAsync();
        await uow.DispatchPendingEventsAsync();

        Assert.Equal(0, SampleEventHandler.CallCount);
        Assert.Single(sample.Events);

        await tx.CommitAsync();
        await uow.DispatchPendingEventsAsync();
        Assert.Equal(1, SampleEventHandler.CallCount);
    }

    [Fact]
    public async Task RemovedAggregate_EventsStillDispatched()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var uow = CreateUow(db);
        var sample = new Sample { Name = "a" };
        db.Context.Samples.Add(sample);
        await db.Context.SaveChangesAsync();

        sample.Raise(new SampleEvent { SampleId = sample.Id });
        db.Context.Samples.Remove(sample);
        await uow.SaveChangesAsync();

        Assert.Equal(1, SampleEventHandler.CallCount);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task SaveFailure_KeepsEventsOnAggregate_ThenRetrySucceeds()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var uow = CreateUow(db);
        var sample = new Sample { Name = null! };
        sample.Raise(new SampleEvent { SampleId = sample.Id });
        db.Context.Samples.Add(sample);

        await Assert.ThrowsAsync<DbUpdateException>(() => uow.SaveChangesAsync());

        Assert.Equal(0, SampleEventHandler.CallCount);
        Assert.Single(sample.Events);

        sample.Name = "fixed";
        await uow.SaveChangesAsync();

        Assert.Equal(1, SampleEventHandler.CallCount);
        Assert.Empty(sample.Events);
    }

    [Fact]
    public async Task HandlerFailure_AfterSave_DataCommitted_UndeliveredRetained_ThenDrainSucceeds()
    {
        FlakySampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var uow = CreateUow(db, CreateFlakyProvider());
        var sample = new Sample { Name = "a" };
        sample.Raise(new SampleEvent { SampleId = sample.Id });
        db.Context.Samples.Add(sample);

        var exception = await Assert.ThrowsAsync<DomainEventDispatchException>(
            () => uow.SaveChangesAsync());

        Assert.True(exception.Committed);
        Assert.Single(exception.UndeliveredEvents);
        Assert.Equal(1, await db.Context.Samples.CountAsync()); // data committed
        Assert.Single(sample.Events);                            // retained

        FlakySampleEventHandler.Fail = false;
        await uow.DispatchPendingEventsAsync();

        // One failed attempt + exactly one successful delivery.
        Assert.Equal(2, FlakySampleEventHandler.CallCount);
        Assert.Empty(sample.Events);
    }

    [Fact]
    public async Task HandlerRaisedEvents_AreNotDispatchedInSamePass()
    {
        RaisingSampleEventHandler.CallCount = 0;
        await using var db = DbHelper.CreateDb();
        var sample = new Sample { Name = "a" };
        RaisingSampleEventHandler.Aggregate = sample;
        sample.Raise(new SampleEvent { SampleId = sample.Id });
        db.Context.Samples.Add(sample);

        var services = new ServiceCollection();
        services.AddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();
        services.AddScoped<IDomainEventHandler<SampleEvent>, RaisingSampleEventHandler>();
        var provider = services.BuildServiceProvider();
        var uow = CreateUow(db, provider);

        await uow.SaveChangesAsync();

        // First event dispatched (handler raised a second); second waits.
        Assert.Equal(1, RaisingSampleEventHandler.CallCount);
        Assert.Single(sample.Events);

        await uow.DispatchPendingEventsAsync();

        Assert.Equal(2, RaisingSampleEventHandler.CallCount);
        Assert.Empty(sample.Events);
    }

    [Fact]
    public async Task SaveChanges_CancelledToken_Propagates()
    {
        SampleEventHandler.Reset();
        await using var db = DbHelper.CreateDb();
        var uow = CreateUow(db);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await uow.SaveChangesAsync(cts.Token));

        Assert.Equal(0, SampleEventHandler.CallCount);
    }
}
