using DDD.BaseModels;
using DDD.BaseModels.Application;
using DDD.BaseModels.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Test.Infrastructure;
using Xunit;

namespace Test.Application;

/// <summary>Phase 2.4 tests for EfRepository (no implicit save).</summary>
public class EfRepositoryTests
{
    [Fact]
    public async Task Add_ThenGet_ReturnsTrackedInstanceBeforeSave()
    {
        await using var db = DbHelper.CreateDb();
        IRepository<Sample> repository = new EfRepository<TestDbContext, Sample>(db.Context);
        var sample = new Sample { Name = "a" };
        repository.Add(sample);

        // No save happened: the row is not in the database yet...
        Assert.Equal(0, await db.Context.Samples.CountAsync());
        // ...but FindAsync resolves the tracked instance.
        Assert.Same(sample, await repository.GetAsync(sample.Id));
    }

    [Fact]
    public async Task Get_PersistedEntity_ReturnsIt()
    {
        await using var db = DbHelper.CreateDb();
        var sample = new Sample { Name = "a", Value = 3 };
        db.Context.Samples.Add(sample);
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();

        IRepository<Sample> repository = new EfRepository<TestDbContext, Sample>(db.Context);
        var loaded = await repository.GetAsync(sample.Id);

        Assert.NotNull(loaded);
        Assert.Equal("a", loaded!.Name);
        Assert.Equal(3, loaded.Value);
    }

    [Fact]
    public async Task Get_Missing_ReturnsNull()
    {
        await using var db = DbHelper.CreateDb();
        IRepository<Sample> repository = new EfRepository<TestDbContext, Sample>(db.Context);

        Assert.Null(await repository.GetAsync(EntityId.CreateUniqueId()));
    }

    [Fact]
    public async Task Remove_NoImplicitSave()
    {
        await using var db = DbHelper.CreateDb();
        var sample = new Sample { Name = "a" };
        db.Context.Samples.Add(sample);
        await db.Context.SaveChangesAsync();

        IRepository<Sample> repository = new EfRepository<TestDbContext, Sample>(db.Context);
        repository.Remove(sample);

        // Still there until the unit of work saves.
        Assert.Equal(1, await db.Context.Samples.CountAsync());
        await db.Context.SaveChangesAsync();
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }
}
