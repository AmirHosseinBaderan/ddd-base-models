using DDD.BaseModels;
using DDD.BaseModels.Service;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Test.Events;
using Xunit;

#pragma warning disable CS0618, DDDOBS001, DDDOBS002, DDDOBS003 // Legacy 1.x APIs under regression test until their 2.0 deletion; scoped to this file only.

namespace Test.Infrastructure;

/// <summary>Tests for the consumer-facing registration helpers in DddConfig.</summary>
public class ConfigTests
{
    [Fact]
    public void AddDDDBaseServices_RegistersScopedOpenGenericCudServices()
    {
        var services = new ServiceCollection();
        services.AddDDDBaseServices();

        var baseCud = Assert.Single(services,
            d => d.ServiceType == typeof(IBaseCud<,>));
        Assert.Equal(typeof(BaseCud<,>), baseCud.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, baseCud.Lifetime);

        var fluentCud = Assert.Single(services,
            d => d.ServiceType == typeof(IFluentCud<,>));
        Assert.Equal(typeof(FluentCud<,>), fluentCud.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, fluentCud.Lifetime);
    }

    [Fact]
    public async Task AddDDDBaseServices_ResolvesWorkingCudFromProvider()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        try
        {
            var services = new ServiceCollection();
            services.AddDbContext<TestDbContext>(options => options.UseSqlite(connection));
            services.AddLogging();
            services.AddDDDBaseServices();

            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
            context.Database.EnsureCreated();

            var cud = scope.ServiceProvider.GetRequiredService<IBaseCud<TestDbContext, Sample>>();
            var ok = await cud.InsertAsync(new Sample { Name = "a", Value = 1 });

            Assert.True(ok);
            Assert.Equal(1, await context.Samples.CountAsync());
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }

    [Fact]
    public void ConfigDDDEvents_RegistersSingletonDispatcherAndScansHandlers()
    {
        SampleEventHandler.Reset();
        var services = new ServiceCollection();
        services.ConfigDDDEvents(typeof(SampleEventHandler).Assembly);

        var dispatcher = Assert.Single(services,
            d => d.ServiceType == typeof(IDomainEventDispatcher));
        Assert.Equal(typeof(DomainEventDispatcher), dispatcher.ImplementationType);
        Assert.Equal(ServiceLifetime.Singleton, dispatcher.Lifetime);

        // Assembly scan must find the test handler(s) for SampleEvent as scoped.
        Assert.Contains(services, d =>
            d.ServiceType == typeof(IDomainEventHandler<SampleEvent>)
            && d.ImplementationType == typeof(SampleEventHandler)
            && d.Lifetime == ServiceLifetime.Scoped);
    }

    [Fact]
    public async Task ConfigDDDEvents_ResolvesDispatcher_ForAssemblyWithoutHandlers()
    {
        SampleEventHandler.Reset();
        var services = new ServiceCollection();
        // The library assembly itself contains no IDomainEventHandler<T>.
        services.ConfigDDDEvents(typeof(DomainEventDispatcher).Assembly);

        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<IDomainEventDispatcher>();

        // No handlers registered: dispatch is a no-op and does not throw.
        await dispatcher.DispatchAsync(new List<IDomainEvent> { new SampleEvent() }, CancellationToken.None);

        Assert.Equal(0, SampleEventHandler.CallCount);
    }
    [Fact]
    public void AddDddBase_RegistersDispatcherAndTimeProvider()
    {
        var services = new ServiceCollection();
        services.AddDddBase();

        Assert.Contains(services, d =>
            d.ServiceType == typeof(IDomainEventDispatcher)
            && d.ImplementationType == typeof(DomainEventDispatcher)
            && d.Lifetime == ServiceLifetime.Singleton);
        Assert.Contains(services, d =>
            d.ServiceType == typeof(TimeProvider)
            && d.Lifetime == ServiceLifetime.Singleton);
    }

    [Fact]
    public void AddDddBase_IsIdempotent_WhenCalledTwice()
    {
        var services = new ServiceCollection();
        services.AddDddBase(o => o.ScanAssemblies(typeof(SampleEventHandler).Assembly));
        services.AddDddBase(o => o.ScanAssemblies(typeof(SampleEventHandler).Assembly));

        Assert.Single(services, d => d.ServiceType == typeof(IDomainEventDispatcher));
        Assert.Single(services, d => d.ServiceType == typeof(TimeProvider));
        Assert.Single(services, d =>
            d.ServiceType == typeof(IDomainEventHandler<SampleEvent>)
            && d.ImplementationType == typeof(SampleEventHandler));
    }

    [Fact]
    public void AddDddBase_ScanAssemblies_RegistersHandlersScoped()
    {
        var services = new ServiceCollection();
        services.AddDddBase(o => o.ScanAssemblies(typeof(SampleEventHandler).Assembly));

        Assert.Contains(services, d =>
            d.ServiceType == typeof(IDomainEventHandler<SampleEvent>)
            && d.ImplementationType == typeof(SampleEventHandler)
            && d.Lifetime == ServiceLifetime.Scoped);
    }

    [Fact]
    public async Task AddDddBase_ResolvesDispatcher_DispatchWithoutHandlersIsNoOp()
    {
        SampleEventHandler.Reset();
        var services = new ServiceCollection();
        services.AddDddBase(o => o.ScanAssemblies(typeof(DomainEventDispatcher).Assembly));

        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<IDomainEventDispatcher>();

        await dispatcher.DispatchAsync(new List<IDomainEvent> { new SampleEvent() }, CancellationToken.None);

        Assert.Equal(0, SampleEventHandler.CallCount);
    }

}
#pragma warning restore CS0618, DDDOBS001, DDDOBS002, DDDOBS003
