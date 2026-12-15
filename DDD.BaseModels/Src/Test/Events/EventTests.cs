using DDD.BaseModels;
using Microsoft.Extensions.DependencyInjection;
using Test.Infrastructure;
using Xunit;

#pragma warning disable CS0618, DDDOBS001, DDDOBS002, DDDOBS003 // Legacy 1.x APIs under regression test until their 2.0 deletion; scoped to this file only.

namespace Test.Events;

public class DomainEventTests
{
    [Fact]
    public async Task DispatchAsync_InvokesRegisteredHandler()
    {
        SampleEventHandler.Reset();
        await using var provider = DbHelper.CreateDispatcherProvider();
        var dispatcher = provider.GetRequiredService<IDomainEventDispatcher>();

        await dispatcher.DispatchAsync(new List<IDomainEvent> { new SampleEvent() }, CancellationToken.None);

        Assert.Equal(1, SampleEventHandler.CallCount);
        Assert.NotNull(SampleEventHandler.LastEvent);
    }

    [Fact]
    public async Task BeforeSaveChanges_DispatchesAndClearsAggregateEvents()
    {
        SampleEventHandler.Reset();
        await using var provider = DbHelper.CreateDispatcherProvider();
        var dispatcher = provider.GetRequiredService<IDomainEventDispatcher>();

        var db = DbHelper.CreateDb();
        try
        {
            var sample = new Sample { Name = "before-save" };
            sample.Raise(new SampleEvent { SampleId = sample.Id });
            db.Context.Samples.Add(sample);

            await db.Context.BeforeSaveChanges(dispatcher, CancellationToken.None);

            Assert.Equal(1, SampleEventHandler.CallCount);
            Assert.Empty(sample.Events); // events cleared after dispatch
        }
        finally
        {
            await db.DisposeAsync();
        }
    }

    // Regression (Phase 0 bug 6): events are cleared only after a successful
    // dispatch. If a handler throws, the exception propagates and the
    // aggregate keeps its events (previously they were cleared first and lost).
    [Fact]
    public async Task BeforeSaveChanges_HandlerThrows_RetainsEventsAndPropagates()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();
        services.AddScoped<IDomainEventHandler<SampleEvent>, ThrowingSampleEventHandler>();
        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<IDomainEventDispatcher>();

        var db = DbHelper.CreateDb();
        try
        {
            var sample = new Sample { Name = "before-save" };
            sample.Raise(new SampleEvent { SampleId = sample.Id });
            db.Context.Samples.Add(sample);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                db.Context.BeforeSaveChanges(dispatcher, CancellationToken.None));

            Assert.Single(sample.Events); // retained for a later retry
        }
        finally
        {
            await db.DisposeAsync();
        }
    }

    [Fact]
    public void DomainEventDispatchException_CarriesShape()
    {
        var undelivered = new List<IDomainEvent> { new SampleEvent(), new SampleEvent() };
        var inner = new InvalidOperationException("handler boom");

        var exception = new DomainEventDispatchException(undelivered, inner);

        Assert.True(exception.Committed);
        Assert.Same(undelivered, exception.UndeliveredEvents);
        Assert.Same(inner, exception.InnerException);
        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
    }

    [Fact]
    public void DomainEventDispatchException_NullArguments_Throw()
    {
        var inner = new InvalidOperationException("boom");
        Assert.Throws<ArgumentNullException>(() =>
            new DomainEventDispatchException(null!, inner));
        Assert.Throws<ArgumentNullException>(() =>
            new DomainEventDispatchException(new List<IDomainEvent>(), null!));
    }

    // Phase 2.1: the typed dispatcher must reach non-public handler types
    // (the old dynamic dispatch threw RuntimeBinderException for them).
    [Fact]
    public async Task Dispatch_NonPublicHandler_Works()
    {
        NonPublicSampleEventHandler.CallCount = 0;
        var services = new ServiceCollection();
        services.AddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();
        services.AddScoped<IDomainEventHandler<SampleEvent>, NonPublicSampleEventHandler>();
        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<IDomainEventDispatcher>();

        await dispatcher.DispatchAsync(new List<IDomainEvent> { new SampleEvent() }, CancellationToken.None);

        Assert.Equal(1, NonPublicSampleEventHandler.CallCount);
    }

    [Fact]
    public async Task Dispatch_NoHandlers_IsNoOp()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();
        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<IDomainEventDispatcher>();

        await dispatcher.DispatchAsync(new List<IDomainEvent> { new SampleEvent() }, CancellationToken.None);
    }

    [Fact]
    public async Task Dispatch_MultipleHandlers_RunInRegistrationOrderPerEvent()
    {
        RecordingOrder.Reset();
        var services = new ServiceCollection();
        services.AddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();
        services.AddScoped<IDomainEventHandler<SampleEvent>, FirstRecordingHandler>();
        services.AddScoped<IDomainEventHandler<SampleEvent>, SecondRecordingHandler>();
        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<IDomainEventDispatcher>();

        await dispatcher.DispatchAsync(
            new List<IDomainEvent> { new SampleEvent(), new SampleEvent() }, CancellationToken.None);

        Assert.Equal(new[] { "first", "second", "first", "second" }, RecordingOrder.Entries);
    }
}

/// <summary>Handler that always fails, to prove events survive a throwing dispatch.
/// Must be public: the dynamic dispatcher cannot call private handler types.</summary>
public sealed class ThrowingSampleEventHandler : IDomainEventHandler<SampleEvent>
{
    public Task HandleAsync(SampleEvent domainEvent, CancellationToken ct = default)
        => Task.FromException(new InvalidOperationException("handler boom"));
}

/// <summary>Non-public (internal) handler: dynamic dispatch could not call it.</summary>
sealed class NonPublicSampleEventHandler : IDomainEventHandler<SampleEvent>
{
    public static int CallCount;

    public Task HandleAsync(SampleEvent domainEvent, CancellationToken ct = default)
    {
        CallCount++;
        return Task.CompletedTask;
    }
}

static class RecordingOrder
{
    public static readonly List<string> Entries = [];

    public static void Reset() => Entries.Clear();
}

sealed class FirstRecordingHandler : IDomainEventHandler<SampleEvent>
{
    public Task HandleAsync(SampleEvent domainEvent, CancellationToken ct = default)
    {
        RecordingOrder.Entries.Add("first");
        return Task.CompletedTask;
    }
}

sealed class SecondRecordingHandler : IDomainEventHandler<SampleEvent>
{
    public Task HandleAsync(SampleEvent domainEvent, CancellationToken ct = default)
    {
        RecordingOrder.Entries.Add("second");
        return Task.CompletedTask;
    }
}
#pragma warning restore CS0618, DDDOBS001, DDDOBS002, DDDOBS003
