using System.Data;
using DDD.BaseModels;
using DDD.BaseModels.Service;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Test.Infrastructure;
using Xunit;

#pragma warning disable CS0618, DDDOBS001, DDDOBS002, DDDOBS003 // Legacy 1.x APIs under regression test until their 2.0 deletion; scoped to this file only.

namespace Test.Cud;

public class BaseCudTests
{
    private static BaseCud<TestDbContext, Sample> CreateCud(TestDb db)
        => new(db.Context, NullLogger<IBaseCud<TestDbContext, Sample>>.Instance);

    [Fact]
    public async Task InsertAsync_Single_PersistsEntity()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var ok = await cud.InsertAsync(new Sample { Name = "a", Value = 1 });

        Assert.True(ok);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task InsertAsync_List_PersistsAll()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var ok = await cud.InsertAsync(new[]
        {
            new Sample { Name = "a", Value = 1 },
            new Sample { Name = "b", Value = 2 },
        });

        Assert.True(ok);
        Assert.Equal(2, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task UpdateAsync_ModifiesExistingEntity()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        var entity = new Sample { Name = "a", Value = 1 };
        await cud.InsertAsync(entity);

        entity.Name = "a2";
        entity.Value = 10;
        var ok = await cud.UpdateAsync(entity);

        Assert.True(ok);
        var fromDb = await db.Context.Samples.FindAsync(entity.Id);
        Assert.Equal("a2", fromDb!.Name);
        Assert.Equal(10, fromDb.Value);
    }

    [Fact]
    public async Task DeleteAsync_ById_RemovesEntity()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        var entity = new Sample { Name = "a", Value = 1 };
        await cud.InsertAsync(entity);

        var ok = await cud.DeleteAsync(entity.Id);

        Assert.True(ok);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task DeleteAsync_ByEntity_RemovesEntity()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        var entity = new Sample { Name = "a", Value = 1 };
        await cud.InsertAsync(entity);

        var ok = await cud.DeleteAsync(entity);

        Assert.True(ok);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task DeleteAsync_ByPredicate_RemovesMatching()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        await cud.InsertAsync(new[] { new Sample { Name = "keep" }, new Sample { Name = "drop" } });

        var ok = await cud.DeleteAsync((Sample s) => s.Name == "drop");

        Assert.True(ok);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
        Assert.Equal("keep", (await db.Context.Samples.SingleAsync()).Name);
    }

    [Fact]
    public async Task InsertAsync_Functional_CreatesWhenNotExists()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var result = await cud.InsertAsync(
            existExpression: s => s.Name == "dup",
            exist: () => "exists",
            create: () => new Sample { Name = "dup", Value = 1 },
            final: created => created is null ? "inserted-null" : "inserted");

        Assert.Equal("inserted", result);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task InsertAsync_Functional_ReturnsExistWhenAlreadyPresent()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        await cud.InsertAsync(new Sample { Name = "dup", Value = 1 });

        var result = await cud.InsertAsync(
            existExpression: s => s.Name == "dup",
            exist: () => "exists",
            create: () => new Sample { Name = "dup", Value = 2 },
            final: _ => "inserted");

        Assert.Equal("exists", result);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task UpdateAsync_Functional_UpdatesWhenFound()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        var entity = new Sample { Name = "u", Value = 1 };
        await cud.InsertAsync(entity);

        var result = await cud.UpdateAsync(
            id: entity.Id,
            notFound: () => "notfound",
            final: updated => updated is null ? "update-failed" : "updated",
            update: e =>
            {
                e.Value = 99;
                return e;
            });

        Assert.Equal("updated", result);
        Assert.Equal(99, (await db.Context.Samples.FindAsync(entity.Id))!.Value);
    }

    [Fact]
    public async Task UpdateAsync_Functional_ReturnsNotFoundForMissingId()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var result = await cud.UpdateAsync(
            id: EntityId.CreateUniqueId(),
            notFound: () => "notfound",
            final: _ => "updated",
            update: e => e);

        Assert.Equal("notfound", result);
    }

    [Fact]
    public async Task Transaction_Commit_PersistsAllChanges()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await cud.BeginTransactionAsync();
        await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
        await cud.InsertAsync(new Sample { Name = "b", Value = 2 });
        var committed = await cud.CommitAsync();

        Assert.True(committed);
        Assert.Equal(2, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task Transaction_Rollback_DiscardsPendingChanges()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await cud.BeginTransactionAsync();
        await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
        await cud.InsertAsync(new Sample { Name = "b", Value = 2 });
        await cud.RollbackAsync();

        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task IsInTransaction_TracksTransactionLifecycle()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        Assert.False(cud.IsInTransaction);

        await cud.BeginTransactionAsync();
        Assert.True(cud.IsInTransaction);

        await cud.CommitAsync();
        Assert.False(cud.IsInTransaction);

        await cud.BeginTransactionAsync();
        Assert.True(cud.IsInTransaction);

        await cud.RollbackAsync();
        Assert.False(cud.IsInTransaction);
    }

    [Fact]
    public async Task BeginTransactionAsync_WithOptions_BeginsWithIsolationLevel()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var began = await cud.BeginTransactionAsync(
            new CudTransactionOptions { IsolationLevel = IsolationLevel.Serializable });
        await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
        var committed = await cud.CommitAsync();

        Assert.True(began);
        Assert.True(committed);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task BeginTransactionAsync_AlreadyInTransaction_JoinsExistingTransaction()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await cud.BeginTransactionAsync();
        // Second begin (even with options) must not start a nested transaction or throw.
        await cud.BeginTransactionAsync(
            new CudTransactionOptions { IsolationLevel = IsolationLevel.Serializable });
        await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
        var committed = await cud.CommitAsync();

        Assert.True(committed);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
        Assert.False(cud.IsInTransaction);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WorkTrue_CommitsAllChanges()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var ok = await cud.ExecuteInTransactionAsync(async () =>
        {
            await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
            await cud.InsertAsync(new[] { new Sample { Name = "b", Value = 2 } });

            // Changes are deferred inside the transaction: nothing is persisted yet.
            Assert.Equal(0, await db.Context.Samples.CountAsync());
            Assert.True(cud.IsInTransaction);
            return true;
        });

        Assert.True(ok);
        Assert.False(cud.IsInTransaction);
        Assert.Equal(2, await db.Context.Samples.CountAsync());

        // Auto-save is restored after the transaction: a plain insert persists immediately.
        await cud.InsertAsync(new Sample { Name = "c", Value = 3 });
        Assert.Equal(3, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WorkFalse_RollsBackAllChanges()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var ok = await cud.ExecuteInTransactionAsync(async () =>
        {
            await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
            return false;
        });

        Assert.False(ok);
        Assert.False(cud.IsInTransaction);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WorkThrows_RollsBackAndRethrows()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => cud.ExecuteInTransactionAsync(async () =>
        {
            await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
            throw new InvalidOperationException("boom");
        }));

        Assert.False(cud.IsInTransaction);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_Generic_ReturnsResultAndCommits()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var result = await cud.ExecuteInTransactionAsync(async () =>
        {
            await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
            await cud.InsertAsync(new Sample { Name = "b", Value = 2 });
            return "done";
        });

        Assert.Equal("done", result);
        Assert.Equal(2, await db.Context.Samples.CountAsync());
        Assert.False(cud.IsInTransaction);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_Generic_WorkThrows_RollsBackAndRethrows()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => cud.ExecuteInTransactionAsync<string>(async () =>
        {
            await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
            throw new InvalidOperationException("boom");
        }));

        Assert.False(cud.IsInTransaction);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WithOptions_UsesIsolationLevel()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var ok = await cud.ExecuteInTransactionAsync(async () =>
        {
            await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
            return true;
        }, new CudTransactionOptions { IsolationLevel = IsolationLevel.Serializable });

        Assert.True(ok);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_Nested_JoinsAmbientTransaction()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var ok = await cud.ExecuteInTransactionAsync(async () =>
        {
            await cud.InsertAsync(new Sample { Name = "outer", Value = 1 });

            var innerOk = await cud.ExecuteInTransactionAsync(async () =>
            {
                await cud.InsertAsync(new Sample { Name = "inner", Value = 2 });
                return true;
            });

            return innerOk;
        });

        Assert.True(ok);
        Assert.Equal(2, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_NestedInnerFalse_OuterRollsBackWhenItReturnsFalse()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        var ok = await cud.ExecuteInTransactionAsync(async () =>
        {
            await cud.InsertAsync(new Sample { Name = "outer", Value = 1 });

            // The inner call joins the ambient transaction: returning false does not
            // roll back by itself; the outer work decides and returns false here.
            return await cud.ExecuteInTransactionAsync(async () =>
            {
                await cud.InsertAsync(new Sample { Name = "inner", Value = 2 });
                return false;
            });
        });

        Assert.False(ok);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_NullWork_ThrowsArgumentNullException()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await Assert.ThrowsAsync<ArgumentNullException>(() => cud.ExecuteInTransactionAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => cud.ExecuteInTransactionAsync<string>(null!));
    }

    [Fact]
    public async Task Rollback_DetachesTrackedChanges_LaterSaveDoesNotResurrectThem()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await cud.BeginTransactionAsync();
        await cud.InsertAsync(new Sample { Name = "ghost", Value = 1 });
        await cud.RollbackAsync();

        await cud.InsertAsync(new Sample { Name = "real", Value = 2 });

        Assert.Equal(1, await db.Context.Samples.CountAsync());
        Assert.Equal("real", (await db.Context.Samples.SingleAsync()).Name);
    }

    // Regression (Phase 0 bug 1): success means "no exception", not "rows > 0".
    // A save/commit with zero pending changes must return true.
    [Fact]
    public async Task SaveAsync_NoPendingChanges_ReturnsTrue()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        await cud.InsertAsync(new Sample { Name = "a", Value = 1 });

        // Nothing pending: SaveChangesAsync writes 0 rows but does not fail.
        var ok = await cud.SaveAsync();

        Assert.True(ok);
    }

    [Fact]
    public async Task CommitAsync_EmptyTransaction_ReturnsTrue()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await cud.BeginTransactionAsync();
        var committed = await cud.CommitAsync();

        Assert.True(committed);
        Assert.False(cud.IsInTransaction);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_Generic_EmptyWork_ReturnsResult()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        // Previously threw InvalidOperationException: the empty commit
        // returned false (0 rows) and was treated as a commit failure.
        var result = await cud.ExecuteInTransactionAsync(async () =>
        {
            await Task.Yield();
            return "done";
        });

        Assert.Equal("done", result);
        Assert.False(cud.IsInTransaction);
    }

    [Fact]
    public async Task DeleteAsync_MissingId_ReturnsTrue()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        // Deleting a non-existent id writes 0 rows but does not fail:
        // under the corrected semantics success means "no exception".
        var ok = await cud.DeleteAsync(EntityId.CreateUniqueId());

        Assert.True(ok);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    // Regression (Phase 0 bug 2): cancellation must propagate, not be
    // swallowed by the catch-all bool paths and reported as false.
    private static CancellationToken CancelledToken()
    {
        var cts = new CancellationTokenSource();
        cts.Cancel();
        return cts.Token;
    }

    // Regression (Phase 0 bug 4): a failed commit must roll back with
    // CancellationToken.None (never the possibly-cancelled caller token),
    // must not let a rollback failure mask the original error, and must
    // leave no transaction open.
    [Fact]
    public async Task CommitAsync_CancelledToken_RollsBackAndRethrowsOriginal()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await cud.BeginTransactionAsync();
        await cud.InsertAsync(new Sample { Name = "a", Value = 1 });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cud.CommitAsync(CancelledToken()));

        Assert.False(cud.IsInTransaction);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task CommitAsync_SaveFailure_RollsBackAndReturnsFalse()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        var entity = new Sample { Name = "a", Value = 1 };

        await cud.BeginTransactionAsync();
        // Name is a required column: staging a null name makes the
        // commit-time SaveChanges fail inside the transaction.
        entity.Name = null!;
        await cud.InsertAsync(entity);

        var committed = await cud.CommitAsync();

        Assert.False(committed);
        Assert.False(cud.IsInTransaction);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task RollbackAsync_CancelledToken_StillClearsTransactionState()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await cud.BeginTransactionAsync();
        await cud.InsertAsync(new Sample { Name = "a", Value = 1 });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cud.RollbackAsync(CancelledToken()));

        Assert.False(cud.IsInTransaction);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    // Regression (Phase 0 bug 5 + typed-key overloads): callback overloads
    // accept a CancellationToken, and id-based APIs accept a typed EntityId.
    [Fact]
    public async Task InsertAsync_Functional_CancelledToken_ThrowsOperationCanceled()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cud.InsertAsync(
                existExpression: s => s.Name == "dup",
                exist: () => "exists",
                create: () => new Sample { Name = "dup" },
                final: created => "inserted",
                cancellationToken: CancelledToken()));
    }

    [Fact]
    public async Task UpdateAsync_Functional_CancelledToken_ThrowsOperationCanceled()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cud.UpdateAsync(
                id: EntityId.CreateUniqueId(),
                notFound: () => "notfound",
                final: (Sample? updated) => "updated",
                update: e => e,
                cancellationToken: CancelledToken()));
    }

    [Fact]
    public async Task DeleteAsync_ByEntityId_RemovesEntity()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        var entity = new Sample { Name = "a", Value = 1 };
        await cud.InsertAsync(entity);

        EntityId id = entity.Id;
        var ok = await cud.DeleteAsync(id);

        Assert.True(ok);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task UpdateAsync_Functional_ByEntityId_UpdatesWhenFound()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        var entity = new Sample { Name = "u", Value = 1 };
        await cud.InsertAsync(entity);

        EntityId id = entity.Id;
        var result = await cud.UpdateAsync(
            id: id,
            notFound: () => "notfound",
            final: updated => updated is null ? "update-failed" : "updated",
            update: e =>
            {
                e.Value = 42;
                return e;
            });

        Assert.Equal("updated", result);
        Assert.Equal(42, (await db.Context.Samples.FindAsync(id))!.Value);
    }

    [Fact]
    public async Task InsertAsync_CancelledToken_ThrowsOperationCanceled()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cud.InsertAsync(new Sample { Name = "a" }, CancelledToken()));
    }

    [Fact]
    public async Task UpdateAsync_CancelledToken_ThrowsOperationCanceled()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cud.UpdateAsync(new Sample { Name = "a" }, CancelledToken()));
    }

    [Fact]
    public async Task DeleteAsync_CancelledToken_ThrowsOperationCanceled()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);
        var entity = new Sample { Name = "a" };
        await cud.InsertAsync(entity);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cud.DeleteAsync(entity, CancelledToken()));
    }

    // Regression (Phase 0 bug 3): the service must never dispose a
    // DbContext it did not create; the DI scope owns the context.
    [Fact]
    public async Task DisposeAsync_DoesNotDisposeContext()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await cud.DisposeAsync();

        // Context still usable by its owner (throws ObjectDisposedException
        // if the service disposed it).
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task DisposeAsync_WithTransaction_DisposesTransactionOnly()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await cud.BeginTransactionAsync();
        await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
        await cud.DisposeAsync();

        Assert.False(cud.IsInTransaction);
        Assert.Equal(0, await db.Context.Samples.CountAsync());
    }

    [Fact]
    public async Task SaveAsync_CancelledToken_ThrowsOperationCanceled()
    {
        await using var db = DbHelper.CreateDb();
        var cud = CreateCud(db);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cud.SaveAsync(CancelledToken()));
    }
}
#pragma warning restore CS0618, DDDOBS001, DDDOBS002, DDDOBS003
