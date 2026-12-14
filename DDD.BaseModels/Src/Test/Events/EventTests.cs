using DDD.BaseModels;
using Microsoft.Extensions.DependencyInjection;
using Test.Infrastructure;
using Xunit;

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
}

/// <summary>Handler that always fails, to prove events survive a throwing dispatch.
/// Must be public: the dynamic dispatcher cannot call private handler types.</summary>
public sealed class ThrowingSampleEventHandler : IDomainEventHandler<SampleEvent>
{
    public Task HandleAsync(SampleEvent domainEvent, CancellationToken ct = default)
        => Task.FromException(new InvalidOperationException("handler boom"));
}
