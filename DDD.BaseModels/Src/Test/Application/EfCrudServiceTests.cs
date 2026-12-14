using DDD.BaseModels;
using DDD.BaseModels.Application;
using DDD.BaseModels.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Test.Infrastructure;
using Xunit;

namespace Test.Application;

/// <summary>Concurrency-token aggregate for crud/interceptor tests.</summary>
public class TokenSample : AggregateRootBase, IHasConcurrencyToken
{
    public TokenSample() => Id = EntityId.CreateUniqueId();

    public string Name { get; set; } = "";
    public int Value { get; set; }
    public string? ConcurrencyToken { get; set; }

    public void RaiseEvent() => AddEvent(new SampleEvent { SampleId = Id });
}

/// <summary>Context mapping TokenSample (EntityId converter + concurrency token).</summary>
public sealed class CrudTestDbContext(DbContextOptions<CrudTestDbContext> options) : DbContext(options)
{
    public DbSet<TokenSample> TokenSamples => Set<TokenSample>();
    public DbSet<Sample> Samples => Set<Sample>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var converter = new ValueConverter<EntityId, Guid>(id => id.Value, guid => EntityId.Create(guid));
        foreach (var type in new[] { typeof(TokenSample), typeof(Sample) })
        {
            var builder = modelBuilder.Entity(type);
            builder.Property("Id").HasConversion(converter);
            builder.HasKey("Id");
            builder.Property("Id").ValueGeneratedNever();
            builder.Ignore("Events");
        }

        modelBuilder.Entity<TokenSample>()
            .Property(e => e.ConcurrencyToken)
            .IsConcurrencyToken()
            .ValueGeneratedNever();
    }
}

/// <summary>Shared in-memory database + context factory for crud tests.</summary>
public sealed class CrudDb : IAsyncDisposable
{
    private readonly DbContextOptions<CrudTestDbContext> _options;

    public SqliteConnection Connection { get; }
    public CrudTestDbContext Context { get; }

    private CrudDb(DbContextOptions<CrudTestDbContext> options, CrudTestDbContext context, SqliteConnection connection)
    {
        _options = options;
        Context = context;
        Connection = connection;
    }

    public static CrudDb Create()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<CrudTestDbContext>()
            .UseSqlite(connection)
            .Options;
        var context = new CrudTestDbContext(options);
        context.Database.EnsureCreated();
        return new CrudDb(options, context, connection);
    }

    public CrudTestDbContext CreateSecondContext() => new(_options);

    public EfCrudService<CrudTestDbContext, TokenSample> CreateCrud(CrudTestDbContext? context = null)
    {
        var ctx = context ?? Context;
        var uow = new EfUnitOfWork<CrudTestDbContext>(
            ctx, new DomainEventDispatcher(DbHelper.CreateDispatcherProvider()));
        return new EfCrudService<CrudTestDbContext, TokenSample>(ctx, uow);
    }

    public EfUnitOfWork<CrudTestDbContext> CreateUow(CrudTestDbContext? context = null)
    {
        var ctx = context ?? Context;
        return new EfUnitOfWork<CrudTestDbContext>(
            ctx, new DomainEventDispatcher(DbHelper.CreateDispatcherProvider()));
    }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        await Connection.DisposeAsync();
    }
}

/// <summary>Phase 2.5 tests for EfCrudService.</summary>
public class EfCrudServiceTests
{
    [Fact]
    public async Task AddAndSave_PersistsAndReturnsEntity()
    {
        await using var db = CrudDb.Create();
        var crud = db.CreateCrud();
        var entity = new TokenSample { Name = "a", ConcurrencyToken = "t1" };

        var result = await crud.AddAndSaveAsync(entity);

        Assert.True(result.IsSuccess);
        Assert.Same(entity, result.Value);
        Assert.Equal(1, await db.Context.TokenSamples.CountAsync());
    }

    [Fact]
    public async Task AddRangeAndSave_ReturnsCount()
    {
        await using var db = CrudDb.Create();
        var crud = db.CreateCrud();

        var result = await crud.AddRangeAndSaveAsync([
            new TokenSample { Name = "a" }, new TokenSample { Name = "b" }]);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value);
        Assert.Equal(2, await db.Context.TokenSamples.CountAsync());
    }

    [Fact]
    public async Task UpdateTracked_MutatedInstance_Persists()
    {
        await using var db = CrudDb.Create();
        var crud = db.CreateCrud();
        var entity = new TokenSample { Name = "a", Value = 1, ConcurrencyToken = "t1" };
        await crud.AddAndSaveAsync(entity);

        entity.Name = "updated";
        entity.Value = 5;
        var result = await crud.UpdateAndSaveAsync(entity);

        Assert.True(result.IsSuccess);
        db.Context.ChangeTracker.Clear();
        var loaded = await db.Context.TokenSamples.FindAsync(entity.Id);
        Assert.Equal("updated", loaded!.Name);
        Assert.Equal(5, loaded.Value);
    }

    [Fact]
    public async Task UpdateTracked_DetachedInstance_Throws()
    {
        await using var db = CrudDb.Create();
        var crud = db.CreateCrud();
        var entity = new TokenSample { Name = "a" };
        await crud.AddAndSaveAsync(entity);
        db.Context.ChangeTracker.Clear();

        var detached = new TokenSample { Id = entity.Id, Name = "x" };
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => crud.UpdateAndSaveAsync(detached));
    }

    [Fact]
    public async Task UpdateDetached_FullRowOverwrite_Persists()
    {
        await using var db = CrudDb.Create();
        var crud = db.CreateCrud();
        var entity = new TokenSample { Name = "a", Value = 1, ConcurrencyToken = "t1" };
        await crud.AddAndSaveAsync(entity);
        db.Context.ChangeTracker.Clear();

        var detached = new TokenSample { Id = entity.Id, Name = "overwritten", Value = 9, ConcurrencyToken = "t1" };
        var result = await crud.UpdateDetachedAndSaveAsync(detached);

        Assert.True(result.IsSuccess);
        db.Context.ChangeTracker.Clear();
        var loaded = await db.Context.TokenSamples.FindAsync(entity.Id);
        Assert.Equal("overwritten", loaded!.Name);
        Assert.Equal(9, loaded.Value);
    }

    [Fact]
    public async Task DeleteById_Missing_ReturnsNotFound()
    {
        await using var db = CrudDb.Create();
        var crud = db.CreateCrud();

        var result = await crud.DeleteAndSaveAsync(EntityId.CreateUniqueId());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Fact]
    public async Task DeleteByIdAndEntityAndRange_Persist()
    {
        await using var db = CrudDb.Create();
        var crud = db.CreateCrud();
        var a = new TokenSample { Name = "a" };
        var b = new TokenSample { Name = "b" };
        var c = new TokenSample { Name = "c" };
        await crud.AddRangeAndSaveAsync([a, b, c]);

        Assert.Equal(1, (await crud.DeleteAndSaveAsync(a.Id)).Value);
        Assert.Equal(1, (await crud.DeleteAndSaveAsync(b)).Value);
        Assert.Equal(1, (await crud.DeleteRangeAndSaveAsync([c])).Value);
        Assert.Equal(0, await db.Context.TokenSamples.CountAsync());
    }

    [Fact]
    public async Task ConcurrencyConflict_ReturnsConflict()
    {
        await using var db = CrudDb.Create();
        var crud1 = db.CreateCrud();
        var entity = new TokenSample { Name = "a", ConcurrencyToken = "t1" };
        await crud1.AddAndSaveAsync(entity);

        // Second context wins the race by rotating the token directly
        // (the interceptor rotation itself is covered in Phase 2.6 tests).
        await using var context2 = db.CreateSecondContext();
        var winner = await context2.TokenSamples.FindAsync(entity.Id);
        winner!.Name = "winner";
        winner.ConcurrencyToken = "t2";
        await context2.SaveChangesAsync();

        // First context still holds token t1: its update must conflict.
        entity.Name = "loser";
        var result = await crud1.UpdateAndSaveAsync(entity);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
    }

    [Fact]
    public async Task UpdateDetached_StaleToken_ReturnsConflict()
    {
        await using var db = CrudDb.Create();
        var crud = db.CreateCrud();
        var entity = new TokenSample { Name = "a", ConcurrencyToken = "t1" };
        await crud.AddAndSaveAsync(entity);

        await using var context2 = db.CreateSecondContext();
        var winner = await context2.TokenSamples.FindAsync(entity.Id);
        winner!.ConcurrencyToken = "t2";
        await context2.SaveChangesAsync();
        await context2.DisposeAsync();

        db.Context.ChangeTracker.Clear();
        var stale = new TokenSample { Id = entity.Id, Name = "stale", ConcurrencyToken = "t1" };
        var result = await crud.UpdateDetachedAndSaveAsync(stale);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
    }

    [Fact]
    public async Task UniqueViolation_PropagatesAsException_NotResult()
    {
        await using var db = CrudDb.Create();
        var crud = db.CreateCrud();

        // Name is a required column: the constraint failure is a
        // DbUpdateException (not a concurrency exception) and must propagate.
        await Assert.ThrowsAsync<DbUpdateException>(async () =>
            await crud.AddAndSaveAsync(new TokenSample { Name = null! }));
    }
}
