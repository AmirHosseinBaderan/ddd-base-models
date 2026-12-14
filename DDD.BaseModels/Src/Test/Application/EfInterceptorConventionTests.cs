using DDD.BaseModels;
using DDD.BaseModels.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Test.Infrastructure;
using Xunit;

namespace Test.Application;

/// <summary>Soft-deletable test aggregate.</summary>
public class SoftSample : AggregateRootBase, ISoftDeletable
{
    public SoftSample() => Id = EntityId.CreateUniqueId();

    public string Name { get; set; } = "";
    public bool IsDeleted { get; set; }
}

/// <summary>Context relying solely on ConfigureDddConventions (no fluent key mapping).</summary>
public sealed class ConventionDbContext(DbContextOptions<ConventionDbContext> options) : DbContext(options)
{
    public DbSet<TokenSample> TokenSamples => Set<TokenSample>();
    public DbSet<SoftSample> SoftSamples => Set<SoftSample>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        => configurationBuilder.ConfigureDddConventions();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.ApplyDddSoftDeleteFilters();
}

/// <summary>Mutable TimeProvider for audit-stamp assertions.</summary>
public sealed class FakeTimeProvider : TimeProvider
{
    public DateTimeOffset UtcNowValue = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => UtcNowValue;
}

/// <summary>Phase 2.6 tests: interceptor, options, conventions.</summary>
public class EfInterceptorConventionTests
{
    private static (TestDbContext Context, SqliteConnection Connection) CreateSampleContext(
        DddSaveChangesInterceptor interceptor)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(interceptor)
            .Options;
        var context = new TestDbContext(options);
        context.Database.EnsureCreated();
        return (context, connection);
    }

    private static (ConventionDbContext Context, SqliteConnection Connection) CreateConventionContext(
        params Microsoft.EntityFrameworkCore.Diagnostics.ISaveChangesInterceptor[] interceptors)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var builder = new DbContextOptionsBuilder<ConventionDbContext>().UseSqlite(connection);
        if (interceptors.Length > 0)
            builder.AddInterceptors(interceptors);
        var context = new ConventionDbContext(builder.Options);
        context.Database.EnsureCreated();
        return (context, connection);
    }

    [Fact]
    public async Task Auditing_Enabled_StampsCreatedAndUpdatedInUtc()
    {
        var clock = new FakeTimeProvider();
        var (context, connection) = CreateSampleContext(
            new DddSaveChangesInterceptor(new DddEntityFrameworkOptions { EnableAuditing = true }, clock));
        await using var _context = context;
        await using var _connection = connection;

        var sample = new Sample { Name = "a" };
        context.Samples.Add(sample);
        await context.SaveChangesAsync();

        Assert.Equal(clock.UtcNowValue.UtcDateTime, sample.CreatedOn);
        Assert.Null(sample.UpdatedOn);

        clock.UtcNowValue = clock.UtcNowValue.AddHours(2);
        sample.Name = "b";
        await context.SaveChangesAsync();

        Assert.Equal(clock.UtcNowValue.UtcDateTime, sample.UpdatedOn);
        Assert.Equal(new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc), sample.CreatedOn);
    }

    [Fact]
    public async Task Auditing_Disabled_DoesNotStamp()
    {
        var (context, connection) = CreateSampleContext(
            new DddSaveChangesInterceptor(new DddEntityFrameworkOptions(), new FakeTimeProvider()));
        await using var _context = context;
        await using var _connection = connection;

        var sample = new Sample { Name = "a" };
        context.Samples.Add(sample);
        await context.SaveChangesAsync();

        Assert.Equal(default(DateTime), sample.CreatedOn);
    }

    [Fact]
    public async Task SoftDelete_Enabled_ConvertsDeleteAndFiltersQueries()
    {
        var (context, connection) = CreateConventionContext(
            new DddSaveChangesInterceptor(new DddEntityFrameworkOptions { EnableSoftDelete = true }, TimeProvider.System));
        await using var _context = context;
        await using var _connection = connection;

        var sample = new SoftSample { Name = "a" };
        context.SoftSamples.Add(sample);
        await context.SaveChangesAsync();

        context.SoftSamples.Remove(sample);
        await context.SaveChangesAsync();

        Assert.True(sample.IsDeleted);
        Assert.Equal(0, await context.SoftSamples.CountAsync());
        Assert.Equal(1, await context.SoftSamples.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task SoftDelete_AllFlagsOff_HardDeletes()
    {
        // AddDddInterceptors with all flags off must not attach conversion behavior:
        // construct options through the provider helper and verify a hard delete.
        var services = new ServiceCollection();
        services.AddSingleton(new DddEntityFrameworkOptions());
        await using var provider = services.BuildServiceProvider();

        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        await using var _connection = connection;
        var options = new DbContextOptionsBuilder<ConventionDbContext>()
            .UseSqlite(connection)
            .AddDddInterceptors(provider)
            .Options;
        var context = new ConventionDbContext((DbContextOptions<ConventionDbContext>)options);
        context.Database.EnsureCreated();

        var sample = new SoftSample { Name = "a" };
        context.SoftSamples.Add(sample);
        await context.SaveChangesAsync();
        context.SoftSamples.Remove(sample);
        await context.SaveChangesAsync();

        Assert.False(sample.IsDeleted);
        Assert.Equal(0, await context.SoftSamples.IgnoreQueryFilters().CountAsync());
        await context.DisposeAsync();
    }

    [Fact]
    public async Task ConcurrencyToken_RotatesOnUpdate_AndStaleSaveConflicts()
    {
        var (context, connection) = CreateConventionContext(
            new DddSaveChangesInterceptor(new DddEntityFrameworkOptions { EnableConcurrencyToken = true }, TimeProvider.System));
        await using var _context = context;
        await using var _connection = connection;

        var sample = new TokenSample { Name = "a" };
        context.TokenSamples.Add(sample);
        await context.SaveChangesAsync();
        var firstToken = sample.ConcurrencyToken;
        Assert.False(string.IsNullOrEmpty(firstToken));

        // Second context updates the row (rotating the token via interceptor).
        var options2 = new DbContextOptionsBuilder<ConventionDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(new DddSaveChangesInterceptor(
                new DddEntityFrameworkOptions { EnableConcurrencyToken = true }, TimeProvider.System))
            .Options;
        await using var context2 = new ConventionDbContext(options2);
        var winner = await context2.TokenSamples.FindAsync(sample.Id);
        winner!.Name = "winner";
        await context2.SaveChangesAsync();
        Assert.NotEqual(firstToken, winner.ConcurrencyToken);

        // First context now holds a stale token.
        sample.Name = "loser";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Conventions_ConverterKeysLoad_EventsIgnored_TokenMarked()
    {
        var (context, connection) = CreateConventionContext();
        await using var _context = context;
        await using var _connection = connection;

        var entityType = context.Model.FindEntityType(typeof(TokenSample));
        Assert.NotNull(entityType);
        Assert.Null(entityType!.FindProperty("Events"));
        Assert.True(entityType.FindProperty(nameof(TokenSample.ConcurrencyToken))!.IsConcurrencyToken);
        Assert.Equal(typeof(Guid), entityType.FindProperty("Id")!.GetValueConverter()!.ProviderClrType);

        var sample = new TokenSample { Name = "a", ConcurrencyToken = "t1" };
        context.TokenSamples.Add(sample);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var loaded = await context.TokenSamples.FindAsync(sample.Id);
        Assert.NotNull(loaded);
        Assert.Equal("a", loaded!.Name);
        Assert.Equal(sample.Id, loaded.Id);
    }

    [Fact]
    public void BaseEntity_ImplementsIAuditable()
    {
        Assert.IsAssignableFrom<IAuditable>(new Sample());
    }
}
