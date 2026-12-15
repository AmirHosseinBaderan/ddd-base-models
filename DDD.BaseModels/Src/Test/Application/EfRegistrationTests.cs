using DDD.BaseModels;
using DDD.BaseModels.Application;
using DDD.BaseModels.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Test.Events;
using Test.Infrastructure;
using Xunit;

namespace Test.Application;

/// <summary>Phase 2.7 tests for AddDddEntityFramework registration.</summary>
public class EfRegistrationTests
{
    [Fact]
    public void AddDddEntityFramework_RegistersScopedServicesAndOptionsSingleton()
    {
        var services = new ServiceCollection();
        services.AddDddEntityFramework<TestDbContext>(o => o.EnableAuditing = true);

        Assert.Contains(services, d =>
            d.ServiceType == typeof(IUnitOfWork)
            && d.ImplementationType == typeof(EfUnitOfWork<TestDbContext>)
            && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d =>
            d.ServiceType == typeof(ITransactionRunner)
            && d.ImplementationType == typeof(EfTransactionRunner<TestDbContext>)
            && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d =>
            d.ServiceType == typeof(IRepository<>)
            && d.ImplementationType == typeof(EfRepository<>)
            && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d =>
            d.ServiceType == typeof(ICrudService<>)
            && d.ImplementationType == typeof(EfCrudService<>)
            && d.Lifetime == ServiceLifetime.Scoped);

        var options = Assert.Single(services, d => d.ServiceType == typeof(DddEntityFrameworkOptions));
        Assert.Equal(ServiceLifetime.Singleton, options.Lifetime);
        Assert.IsType<DddEntityFrameworkOptions>(options.ImplementationInstance);
        Assert.True(((DddEntityFrameworkOptions)options.ImplementationInstance!).EnableAuditing);
    }

    [Fact]
    public void AddDddEntityFramework_IsIdempotent_WhenCalledTwice()
    {
        var services = new ServiceCollection();
        services.AddDddEntityFramework<TestDbContext>(o => o.EnableAuditing = true);
        services.AddDddEntityFramework<TestDbContext>(o => o.EnableSoftDelete = true);

        Assert.Single(services, d => d.ServiceType == typeof(IUnitOfWork));
        Assert.Single(services, d => d.ServiceType == typeof(ITransactionRunner));
        Assert.Single(services, d => d.ServiceType == typeof(IRepository<>));
        Assert.Single(services, d => d.ServiceType == typeof(ICrudService<>));
        var options = Assert.Single(services, d => d.ServiceType == typeof(DddEntityFrameworkOptions));
        var instance = (DddEntityFrameworkOptions)options.ImplementationInstance!;
        Assert.True(instance.EnableAuditing);   // first registration wins
        Assert.False(instance.EnableSoftDelete);
    }

    [Fact]
    public async Task TwoLineSetup_EndToEnd_AuditingAndEventsFlow()
    {
        SampleEventHandler.Reset();
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDddBase();
            services.AddScoped<IDomainEventHandler<SampleEvent>, SampleEventHandler>();
            // Line 1: consumer context with DDD interceptors attached.
            services.AddDbContext<TestDbContext>((sp, o) =>
                o.UseSqlite(connection).AddDddInterceptors(sp));
            // Line 2: DDD EF services bound to the context.
            services.AddDddEntityFramework<TestDbContext>(o => o.EnableAuditing = true);

            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
            context.Database.EnsureCreated();

            var runner = scope.ServiceProvider.GetRequiredService<ITransactionRunner>();
            var repository = scope.ServiceProvider.GetRequiredService<IRepository<Sample>>();
            Sample? created = null;

            var result = await runner.ExecuteAsync(_ =>
            {
                var sample = new Sample { Name = "registered" };
                sample.Raise(new SampleEvent { SampleId = sample.Id });
                created = sample;
                repository.Add(sample);
                return Task.FromResult(Result.Success());
            });

            Assert.True(result.IsSuccess);
            Assert.Equal(1, await context.Samples.CountAsync());
            Assert.Equal(1, SampleEventHandler.CallCount);
            Assert.NotNull(created);
            Assert.NotEqual(default(DateTime), created!.CreatedOn); // auditing interceptor ran
            Assert.Empty(created.Events);
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }
    [Fact]
    public void AddDddEntityFramework_DifferentContext_ThrowsNamingBoth()
    {
        var services = new ServiceCollection();
        services.AddDddEntityFramework<TestDbContext>();

        var exception = Assert.Throws<InvalidOperationException>(
            () => services.AddDddEntityFramework<CrudTestDbContext>());

        Assert.Contains(nameof(TestDbContext), exception.Message);
        Assert.Contains(nameof(CrudTestDbContext), exception.Message);
        Assert.Contains("one DDD EF context per service provider", exception.Message);
    }

    [Fact]
    public void AddDddEntityFramework_SameContextTwice_StaysIdempotent()
    {
        var services = new ServiceCollection();
        services.AddDddEntityFramework<TestDbContext>();
        services.AddDddEntityFramework<TestDbContext>();

        Assert.Single(services, d => d.ServiceType == typeof(IUnitOfWork));
        Assert.Single(services, d => d.ServiceType == typeof(DddEntityFrameworkOptions));
    }

}
