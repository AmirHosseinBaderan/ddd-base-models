# Audit report — `DDD.BaseModels`

Read-only audit of the repository at the git root (solution nested in
`DDD.BaseModels/`). Everything below comes from code in this repo; file:line
references are given so a reviewer can verify. Where the code enforces
something by convention only, that is stated. Unknowns are marked "unclear".
No fixes are proposed; opinions are confined to §9.

Method: all `.cs`/`.csproj`/`.md`/`.sln` files read (excluding `.git/`,
`.idea/`, `bin/`, `obj/`); grep counts over `Src/**/*.cs`; `dotnet build` and
`dotnet test` run from `DDD.BaseModels/` (§6). `AGENTS.md` and the six skills
under `.agents/skills/` were read and cross-checked against the code — two
stale claims found are noted in §1/§7. Code excerpts are verbatim; omissions
inside an excerpt are marked `// ...`.

## 1. Solution map

| Project | Target | Purpose | References (projects / packages + versions) |
|---|---|---|---|
| `DDD.BaseModels` (`Src/DDD.BaseModels/DDD.BaseModels.csproj`) | `net8.0` | Reusable DDD toolkit: domain bases, events, CUD services, query/specification/pagination/DTO helpers | `Microsoft.EntityFrameworkCore` 8.0.19; `Microsoft.EntityFrameworkCore.Relational` 8.0.19 (both direct, `.csproj:15-16`). DI/logging abstractions arrive transitively via EF Core. |
| `Test` (`Src/Test/Test.csproj`) | `net8.0` | xUnit tests for the library; the only consumer-like code in the repo | Project → `DDD.BaseModels`; `Microsoft.EntityFrameworkCore.Sqlite` 8.0.19, `xunit` 2.9.2, `xunit.runner.visualstudio` 2.8.2, `Microsoft.NET.Test.Sdk` 17.12.0, `coverlet.collector` 6.0.2 (`Test.csproj:11-19`). |

Solution: `DDD.BaseModels/DDD.BaseModels.sln` (only the two projects above,
plus a virtual `Src` folder). Dependency direction:

```text
Test ──ProjectReference──► DDD.BaseModels ──► Microsoft.EntityFrameworkCore 8.0.19
                              │              └► Microsoft.EntityFrameworkCore.Relational 8.0.19
                              └─(InternalsVisibleTo "Test", .csproj:20)
Test ──► EF Core Sqlite 8.0.19, xUnit 2.9.2, Microsoft.NET.Test.Sdk 17.12.0, coverlet 6.0.2
```

- Central Package Management: **no.** No `Directory.Packages.props`, no
  `Directory.Build.props`, no `packages.lock.json` found anywhere in the repo;
  every `PackageReference` carries `Version=` inline in its own `.csproj`.
- Publishing: **packed as NuGet on every build** —
  `<GeneratePackageOnBuild>True</GeneratePackageOnBuild>`,
  `<Version>1.9.0</Version>` (`DDD.BaseModels.csproj:7-9`). The audit build
  produced `DDD.BaseModels.1.9.0.nupkg`. `<Title>DDD models </Title>`,
  `RepositoryUrl`/`PackageProjectUrl` =
  `https://github.com/AmirHosseinBaderan/ddd-base-models`. No CI/publish
  workflow exists in the repo (§7), so how/if the package reaches a feed is
  **unclear** from the repo alone.
- Consumers in the repo: **none besides `Test`.** No sample app, no
  `Program`/`Main`, no other `.csproj` (`grep` for `ProjectReference` finds
  only `Test → DDD.BaseModels`). External consumers ("who consumes this") are
  not identifiable from the repo — **unclear** (§10).
- Stale-doc note: `AGENTS.md:18,20` says version `1.8.0` and EF Core is "the
  only direct package". The `.csproj` actually says `1.9.0` and lists two
  direct EF packages. The README header agrees with the `.csproj` (v1.9.0).
- Library defines no `DbContext`, no migrations, no connection strings
  (verified: the only `DbContext` subclass in the repo is the test fixture,
  §5). Consumers supply `TContext : DbContext`.

## 2. Domain building blocks

Present / absent summary (details and code follow):

| Building block | Exists? | Where |
|---|---|---|
| Entity base | Yes | `BaseEntity` (`Models/BaseEntity.cs:3`) |
| Aggregate root | Yes | `IAggregateRoot` + `AggregateRootBase` (`Models/`) |
| Value object | Yes | `ValueObject<T>` (`Models/ValueObject.cs:3`) |
| Domain events + dispatch | Yes | `IDomainEvent`, `IDomainEventHandler<T>`, `IDomainEventDispatcher`, `DomainEventDispatcher`, `PipelineExtensions.BeforeSaveChanges`, fluent `DispatchEvent*` (§2, §3) |
| Auditing fields/interfaces | Fields only | `CreatedOn`/`UpdatedOn` on `BaseEntity`; **no** auditing interface; **library never assigns them** (grep: no `CreatedOn =`/`UpdatedOn =` in library code — consumers/tests must set them) |
| Soft delete | **No** | No `IsDeleted`, soft-delete interface, or query filter found anywhere |
| Concurrency token/row version | **No** | No `Timestamp`, `IsConcurrencyToken`, `RowVersion`, `[ConcurrencyCheck]` found |
| Identity/key type | Yes | Strongly-typed `EntityId` wrapping a `Guid` (below) |
| Multi-tenancy | **No** | No tenant type/property/filter found ("Tenant" grep: 0 hits in `Src/`) |
| `Result`/`Error` types | **No** | No result/error pattern types; failures are `bool`/`false` or exceptions (§3). `PaginationResult<T>` is a pagination DTO, not an error result |

### 2.1 `BaseEntity` (`Src/DDD.BaseModels/Models/BaseEntity.cs`, full)

```csharp
namespace DDD.BaseModels;

public class BaseEntity
{
    public EntityId Id { get; set; } = null!;

    public DateTime CreatedOn { get; set; }

    public DateTime? UpdatedOn { get; set; }
}
```

### 2.2 Identity: `EntityId` (strongly typed, `Guid` inside) (full)

```csharp
namespace DDD.BaseModels;

public class EntityId : ValueObject<EntityId>
{
    public Guid Value { get; set; }

    public override IEnumerable<object> GetEqualityComponents()
    {
        yield return Value;
    }

    public static EntityId Create(Guid value) => new() { Value = value };

    public static EntityId? Create(Guid? value) =>
        value is null ? null : new() { Value = value.Value };

    public static EntityId CreateUniqueId() => Create(Guid.NewGuid());

    public override string ToString() => Value.ToString();

    // ✅ Equality between EntityId ↔ EntityId
    public static bool operator ==(EntityId? left, EntityId? right)
        => Equals(left, right);

    public static bool operator !=(EntityId? left, EntityId? right)
        => !(left == right);

    // ✅ Equality between EntityId ↔ Guid
    public static bool operator ==(EntityId? left, Guid right)
        => left?.Value == right;

    public static bool operator !=(EntityId? left, Guid right)
        => !(left == right);

    public static bool operator ==(Guid left, EntityId? right)
        => right?.Value == left;

    public static bool operator !=(Guid left, EntityId? right)
        => !(left == right);

    public override bool Equals(object? obj)
        => obj is EntityId other && Value == other.Value;

    public override int GetHashCode() => Value.GetHashCode();

    // ✅ Explicit cast from EntityId → Guid
    public static explicit operator Guid(EntityId id) => id.Value;

    // ✅ Implicit cast from Guid → EntityId
    public static implicit operator EntityId(Guid value) => Create(value);
}
```

So an entity id is: a **class** (not record/struct) strongly-typed wrapper
whose single payload is a `Guid` (`Value`, publicly settable). `BaseEntity.Id`
is always this type (never `long`/`int`/`string`/`object`). EF mapping to a
`Guid` column is the consumer's job — the only example is the test fixture's
`ValueConverter<EntityId, Guid>` (§5). Some CUD APIs nevertheless take the id
as `object id` (§3), so at call sites the id may be passed as `EntityId`
(the tests do) or any object EF's `FindAsync` accepts — the required runtime
type is **unclear** from the library code alone.

### 2.3 `ValueObject<T>` (full)

```csharp
namespace DDD.BaseModels;

public abstract class ValueObject<T> where T : ValueObject<T>
{
    public abstract IEnumerable<object> GetEqualityComponents();

    public override bool Equals(object? obj)
        => obj is not null &&
           obj is T valueObject &&
           obj.GetType() == GetType() &&
           GetEqualityComponents().SequenceEqual(valueObject.GetEqualityComponents());

    public static bool operator ==(ValueObject<T>? left, ValueObject<T>? right)
    {
        if (ReferenceEquals(left, right)) return true; // Both are null or same reference
        if (left is null || right is null) return false; // One is null, the other is not
        return left.Equals(right); // Perform actual equality check
    }

    public static bool operator !=(ValueObject<T>? left, ValueObject<T>? right)
            => !(left == right); // Use the updated == operator

    public override int GetHashCode()
        => GetEqualityComponents()
                .Select(x => x?.GetHashCode() ?? 0)
                .Aggregate((x, y) => x ^ y);
}
```

### 2.4 Aggregate root (both files, full)

```csharp
// Models/IAggregateRoot.cs
namespace DDD.BaseModels;

public interface IAggregateRoot
{
    ICollection<IDomainEvent> Events { get; }

    void ClearEvents();
}
```

```csharp
// Models/AggregateRootBase.cs
namespace DDD.BaseModels;

public abstract class AggregateRootBase : BaseEntity, IAggregateRoot
{
    public ICollection<IDomainEvent> Events => [.. _events];

    private readonly List<IDomainEvent> _events;

    protected AggregateRootBase()
    {
        _events = [];
    }

    public void ClearEvents() => _events.Clear();

    protected void AddEvent<TDomainEvent>(TDomainEvent @event)
        where TDomainEvent : IDomainEvent => _events.Add(@event);
}
```

### 2.5 Domain events and dispatching (full types + dispatcher)

```csharp
// Models/IDomainEvent.cs
namespace DDD.BaseModels;

public interface IDomainEvent
{
    public DateTime CreatedOn { get; set; }
}
```

```csharp
// Event/DomainEvent.cs — both interfaces in one file, no abstract event base class provided
namespace DDD.BaseModels;

public interface IDomainEventHandler<T> where T : IDomainEvent
{
    Task HandleAsync(T domainEvent, CancellationToken ct = default);
}

public interface IDomainEventDispatcher
{
    Task DispatchAsync(IEnumerable<IDomainEvent> events, CancellationToken ct = default);
}
```

```csharp
// Event/DomainEventDispatcher.cs (full)
using Microsoft.Extensions.DependencyInjection;

namespace DDD.BaseModels;

public class DomainEventDispatcher(IServiceProvider serviceProvider) : IDomainEventDispatcher
{
    public async Task DispatchAsync(IEnumerable<IDomainEvent> events, CancellationToken ct = default)
    {
        using var scope = serviceProvider.CreateScope();
        var scopedProvider = scope.ServiceProvider;

        foreach (var domainEvent in events)
        {
            var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(domainEvent.GetType());
            var handlers = scopedProvider.GetServices(handlerType);

            foreach (dynamic? handler in handlers)
                if (handler is not null)
                    await handler.HandleAsync((dynamic)domainEvent, ct);
        }
    }
}
```

Dispatch mechanisms that exist (three entry points into the one dispatcher):

1. **Manual**: consumer injects `IDomainEventDispatcher` and calls
   `DispatchAsync(events)` (used directly in tests, §5).
2. **Pipeline**: `PipelineExtensions.BeforeSaveChanges` (§4) collects events
   from tracked aggregates, clears them, then dispatches — intended to be
   called from a consumer `DbContext.SaveChangesAsync` override (per
   `AGENTS.md:104-107` and README); the library itself never overrides
   `SaveChanges`.
3. **Fluent CUD**: `IFluentCudOperation.DispatchEvent*` dispatches after each
   CUD call, before any surrounding transaction commit (§3).

Handlers are found by the consumer's assembly scan in
`DddConfig.ConfigDDDEvents` (§4). `AggregateRootBase.Events` returns a copy
(`[.. _events]`) each access; events are raised only via protected
`AddEvent(...)` from derived behavior methods.

## 3. Persistence abstractions

### 3.1 `IBaseCud<TContext, TEntity>` — full interface (`Service/Base/IBaseCud.cs`)

```csharp
namespace DDD.BaseModels.Service;

public interface IBaseCud<TContext, TEntity> : IAsyncDisposable where TEntity : BaseEntity where TContext : DbContext
{
    Task<bool> InsertAsync(TEntity entity, CancellationToken cancellationToken = default);

    Task<bool> InsertAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(object id, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(TEntity entity, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Expression<Func<TEntity, bool>> where, CancellationToken cancellationToken = default);

    Task<bool> SaveAsync(CancellationToken cancellationToken = default);

    /// <summary>True while an explicit transaction started by this service is active
    /// (operations are deferred until <see cref="CommitAsync"/>).</summary>
    bool IsInTransaction { get; }

    Task<bool> BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts a transaction with the given <paramref name="options"/> (isolation level).
    /// If a transaction is already active the call is a no-op and the existing transaction is joined.</summary>
    Task<bool> BeginTransactionAsync(CudTransactionOptions? options, CancellationToken cancellationToken = default);

    Task<bool> CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);

    // XML doc (lines 37-44) states: begins, runs work (CUD ops deferred),
    // commits when work returns true, rolls back when false; on throw rolls
    // back and rethrows; joins an already-active transaction without owning it.
    Task<bool> ExecuteInTransactionAsync(Func<Task<bool>> work, CudTransactionOptions? options = null,
        CancellationToken cancellationToken = default);

    // XML doc (lines 48-56) states the same shape for the generic overload:
    // on commit failure throws InvalidOperationException.
    Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> work, CudTransactionOptions? options = null,
        CancellationToken cancellationToken = default);

    Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound, Func<TEntity?, Task<TResult>> final,
        Func<TEntity, TEntity> update);

    Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound, Func<TEntity?, TResult> final,
        Func<TEntity, TEntity> update);
    
    Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity, bool>> existExpression,
        Func<TResult> exist, Func<TEntity> create, Func<TEntity?, TResult> final);

    Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity, bool>> existExpression,
        Func<TResult> exist, Func<TEntity> create, Func<TEntity?, Task<TResult>> final);
}
```

### 3.2 Every other repository / service / unit-of-work interface

There is no repository or unit-of-work interface as such; `IBaseCud` +
`IFluentCud` are the persistence services (each instance also acts as a
transaction/unit-of-work scope for its `TContext`/`TEntity` pair — §3.4).

`IFluentCud<,>` and `IFluentCudOperation<,>` (`Service/Base/IFluentCud.cs:18,82`;
member signatures verbatim, `///` doc comments trimmed with `// ...` because
of size — see the file for the docs):

```csharp
// ...
public interface IFluentCud<TContext, TEntity> : IAsyncDisposable
    where TEntity : BaseEntity
    where TContext : DbContext
{
    IFluentCudOperation<TContext, TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default);
    IFluentCudOperation<TContext, TEntity> AddAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);
    IFluentCudOperation<TContext, TEntity> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default);
    IFluentCudOperation<TContext, TEntity> UpdateAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);
    IFluentCudOperation<TContext, TEntity> DeleteAsync(object id, CancellationToken cancellationToken = default);
    IFluentCudOperation<TContext, TEntity> DeleteAsync(TEntity entity, CancellationToken cancellationToken = default);
    IFluentCudOperation<TContext, TEntity> DeleteAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);
    IFluentCudOperation<TContext, TEntity> DeleteAsync(Expression<Func<TEntity, bool>> where, CancellationToken cancellationToken = default);
    bool IsInTransaction { get; }
    Task<bool> BeginTransactionAsync(CancellationToken cancellationToken = default);
    Task<bool> BeginTransactionAsync(CudTransactionOptions? options, CancellationToken cancellationToken = default);
    Task<bool> CommitAsync(CancellationToken cancellationToken = default);
    Task RollbackAsync(CancellationToken cancellationToken = default);
    Task<bool> ExecuteInTransactionAsync(Func<Task<bool>> work, CudTransactionOptions? options = null, CancellationToken cancellationToken = default);
    Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> work, CudTransactionOptions? options = null, CancellationToken cancellationToken = default);
}

public interface IFluentCudOperation<TContext, TEntity>
    where TEntity : BaseEntity
    where TContext : DbContext
{
    IFluentCudOperation<TContext, TEntity> DispatchEvent(bool condition, Func<IDomainEvent> whenTrue, Func<IDomainEvent> whenFalse);
    IFluentCudOperation<TContext, TEntity> DispatchEventIf(bool condition, Func<IDomainEvent> @event);
    IFluentCudOperation<TContext, TEntity> DispatchEvent(Func<IDomainEvent> @event);
    IFluentCudOperation<TContext, TEntity> DispatchEvent(Func<bool, IDomainEvent> onResult);
    Task<bool> ExecuteAsync();
    TaskAwaiter<bool> GetAwaiter();
}
```

`IDomainEventHandler<T>` / `IDomainEventDispatcher`: full text in §2.5.
`ISpecification<T>` (`Service/Specification/ISpecification.cs:7`) — the only
other service-facing interface; member signatures verbatim, docs trimmed:

```csharp
public interface ISpecification<T> where T : BaseEntity
{
    // ...
    Expression<Func<T, bool>>? Criteria { get; }
    List<Expression<Func<T, object>>> Includes { get; }
    List<string> IncludeStrings { get; }
    Expression<Func<T, object>>? OrderBy { get; }
    Expression<Func<T, object>>? OrderByDescending { get; }
    int? Skip { get; }
    int? Take { get; }
    bool IsPagingEnabled { get; }
}
```

### 3.3 Implementing classes

| Class | Visibility | Interface | DI lifetime (as registered in `Config.cs`) | Holds mutable state across calls? | Owns/disposes the `DbContext`? |
|---|---|---|---|---|---|
| `BaseCud<TContext,TEntity>` (`Service/Base/BaseCud.cs:6`) | `internal` | `IBaseCud<,>` | Scoped (`AddDDDBaseServices`) | **Yes**: `_transaction`, `_autoSave`, cached `_dbSet` (`BaseCud.cs:9-12`) | Receives `TContext` via primary constructor; `DisposeAsync` disposes it (`BaseCud.cs:38`) |
| `FluentCud<TContext,TEntity>` (`Service/Base/FluentCud.cs:7`) | `internal sealed` | `IFluentCud<,>` | Scoped | No own transaction state; delegates to the wrapped `IBaseCud` | Not directly; `DisposeAsync` cascades to `cud.DisposeAsync()` (`FluentCud.cs:52-56`) |
| `FluentCudOperation<,>` (`FluentCud.cs:82`) | `internal sealed` | `IFluentCudOperation<,>` | Not registered; created per fluent call | **Yes**: `_dispatchers` list, cached `_task` (`FluentCud.cs:90-91`) | No |
| `DomainEventDispatcher` (`Event/DomainEventDispatcher.cs:5`) | `public` | `IDomainEventDispatcher` | Singleton (`ConfigDDDEvents`) | No (only the injected `IServiceProvider`; creates a scope per dispatch) | No |
| `DtoProfileRegistry` (`Service/Dto/Registry.cs:5`) | `public static` | — (static registry) | n/a (static) | **Yes**: static `Dictionary<Type, List<object>> _profiles` (`Registry.cs:7`) | No |

`BaseCud`/`FluentCud` primary-constructor dependencies
(`BaseCud.cs:6`, `FluentCud.cs:7-9`):

```csharp
internal class BaseCud<TContext, TEntity>(TContext context, ILogger<IBaseCud<TContext, TEntity>> logger)
    : IBaseCud<TContext, TEntity> where TEntity : BaseEntity where TContext : DbContext
```

```csharp
internal sealed class FluentCud<TContext, TEntity>(
    IBaseCud<TContext, TEntity> cud,
    IDomainEventDispatcher dispatcher)
    : IFluentCud<TContext, TEntity>
```

Note (fact): `BaseCud` also declares eight public generic methods
`InsertAsync<TEntity1>` / `UpdateAsync<TEntity1>` / `DeleteAsync<TEntity1>`
(single, list, id, expression forms) at `BaseCud.cs:190-244` that are **not**
on `IBaseCud` — reachable only via the concrete (internal) type by
`InternalsVisibleTo` consumers (i.e. the tests). No call site in `Src/`
uses them (grep §6). All other CUD work funnels through private
`DbSet<TEntity1>`-parameterized helpers (`BaseCud.cs:246-345`).

### 3.4 Transaction / save implementations (full)

Declarations and state (`BaseCud.cs:9-12,27`):

```csharp
    private readonly DbSet<TEntity> _dbSet = context.Set<TEntity>();

    private IDbContextTransaction? _transaction;
    private bool _autoSave = true;
```

```csharp
    public bool IsInTransaction => _transaction is not null;
```

`DisposeAsync` (`BaseCud.cs:29-39`):

```csharp
    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        await context.DisposeAsync();
    }
```

`BeginTransactionAsync` — both overloads + the shared core (`BaseCud.cs:47-65`):

```csharp
    public Task<bool> BeginTransactionAsync(CancellationToken cancellationToken = default)
        => BeginCoreAsync(null, cancellationToken);

    public Task<bool> BeginTransactionAsync(CudTransactionOptions? options,
        CancellationToken cancellationToken = default)
        => BeginCoreAsync(options, cancellationToken);

    private async Task<bool> BeginCoreAsync(CudTransactionOptions? options,
        CancellationToken cancellationToken)
    {
        if (_transaction is not null)
            return true;

        _transaction = options?.IsolationLevel is { } isolationLevel
            ? await context.Database.BeginTransactionAsync(isolationLevel, cancellationToken)
            : await context.Database.BeginTransactionAsync(cancellationToken);
        _autoSave = false;
        return true;
    }
```

`SaveAsync` (`BaseCud.cs:131-145`):

```csharp
    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        if (!_autoSave)
            return true;

        try
        {
            return await context.SaveChangesAsync(cancellationToken) > 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in SaveAsync");
            return false;
        }
    }
```

`CommitAsync` (`BaseCud.cs:147-168`):

```csharp
    public async Task<bool> CommitAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var saved = await context.SaveChangesAsync(cancellationToken) > 0;
            if (_transaction is not null)
            {
                await _transaction.CommitAsync(cancellationToken);
                await _transaction.DisposeAsync();
                _transaction = null;
            }

            _autoSave = true;
            return saved;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in CommitAsync");
            await RollbackAsync(cancellationToken);
            return false;
        }
    }
```

`RollbackAsync` (`BaseCud.cs:170-182`):

```csharp
    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is not null)
        {
            await _transaction.RollbackAsync(cancellationToken);
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        // Detach tracked entities so rolled-back changes are not flushed by a later save.
        context.ChangeTracker.Clear();
        _autoSave = true;
    }
```

`ExecuteInTransactionAsync` — bool overload (`BaseCud.cs:67-92`):

```csharp
    public async Task<bool> ExecuteInTransactionAsync(Func<Task<bool>> work,
        CudTransactionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        // Join an ambient transaction: the outer caller owns commit/rollback.
        if (_transaction is not null)
            return await work();

        await BeginCoreAsync(options, cancellationToken);
        try
        {
            if (!await work())
            {
                await RollbackAsync(CancellationToken.None);
                return false;
            }

            return await CommitAsync(cancellationToken);
        }
        catch
        {
            await TryRollbackAsync();
            throw;
        }
    }
```

`ExecuteInTransactionAsync<TResult>` (`BaseCud.cs:94-117`, plus its rollback
helper `BaseCud.cs:119-129`):

```csharp
    public async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> work,
        CudTransactionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        // Join an ambient transaction: the outer caller owns commit/rollback.
        if (_transaction is not null)
            return await work();

        await BeginCoreAsync(options, cancellationToken);
        try
        {
            var result = await work();
            if (!await CommitAsync(cancellationToken))
                throw new InvalidOperationException(
                    "The transaction could not be committed; all changes were rolled back.");
            return result;
        }
        catch
        {
            await TryRollbackAsync();
            throw;
        }
    }
```

```csharp
    private async Task TryRollbackAsync()
    {
        try
        {
            await RollbackAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Rollback after a failed transactional operation also failed");
        }
    }
```

**How "deferred operations inside a transaction" works**: there is no queue
or command buffer. `BeginCoreAsync` sets `_autoSave = false`
(`BaseCud.cs:63`); every private CUD helper ends with `return await
SaveAsync(...)`, and `SaveAsync` returns `true` immediately when
`!_autoSave` without calling `SaveChangesAsync` (`BaseCud.cs:133-134`).
Entities are added/attached to the context's change tracker immediately
(`AddAsync`/`Update`/`Remove`) but not flushed until `CommitAsync` calls
`SaveChangesAsync` then `CommitAsync` on the EF transaction
(`BaseCud.cs:151-157`). `RollbackAsync` rolls back and calls
`ChangeTracker.Clear()` so staged changes cannot be flushed later
(`BaseCud.cs:179-181`; covered by test `Rollback_DetachesTrackedChanges...`,
`BaseCudTests.cs:424-437`). `FluentCud` transaction members are one-line
delegations to the wrapped `IBaseCud` (`FluentCud.cs:58-79`), but fluent
event dispatches run as each operation executes — i.e. **before** commit
(doc comment `IFluentCud.cs:63,71`; mechanism `FluentCud.cs:154-160`).

### 3.5 Representative CUD implementations (full)

Insert — single (`BaseCud.cs:246-260`) and list (`BaseCud.cs:262-275`):

```csharp
    async Task<bool> InsertAsync<TEntity1>(DbSet<TEntity1> set, TEntity1 entity,
        CancellationToken cancellationToken = default)
        where TEntity1 : BaseEntity
    {
        try
        {
            await set.AddAsync(entity, cancellationToken);
            return await SaveAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in InsertAsync item");
            return false;
        }
    }
```

```csharp
    async Task<bool> InsertAsync<TEntity1>(DbSet<TEntity1> set, IEnumerable<TEntity1> entities,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        try
        {
            await set.AddRangeAsync(entities, cancellationToken);
            return await SaveAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in InsertAsync list");
            return false;
        }
    }
```

Update — single (`BaseCud.cs:277-291`) and list (`BaseCud.cs:293-306`):

```csharp
    async Task<bool> UpdateAsync<TEntity1>(DbSet<TEntity1> set, TEntity1 entity,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        try
        {
            context.Entry(entity).State = EntityState.Modified;
            set.Update(entity);
            return await SaveAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in UpdateAsync item");
            return false;
        }
    }
```

```csharp
    async Task<bool> UpdateAsync<TEntity1>(DbSet<TEntity1> set, IEnumerable<TEntity1> entities,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        try
        {
            set.UpdateRange(entities);
            return await SaveAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in UpdateAsync list");
            return false;
        }
    }
```

Delete — by id (`BaseCud.cs:308-310`), by entity (`BaseCud.cs:312-326`),
by expression (`BaseCud.cs:343-345`); the list form (`BaseCud.cs:328-341`)
is `set.RemoveRange(entities)` + `SaveAsync` in the same try/catch shape:

```csharp
    async Task<bool> DeleteAsync<TEntity1>(DbSet<TEntity1> set, object id,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
        => await DeleteAsync(set, await set.FindAsync(id), cancellationToken);
```

```csharp
    async Task<bool> DeleteAsync<TEntity1>(DbSet<TEntity1> set, TEntity1? entity,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
    {
        try
        {
            if (entity is not null)
                set.Remove(entity);
            return await SaveAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception in DeleteAsync item");
            return false;
        }
    }
```

```csharp
    async Task<bool> DeleteAsync<TEntity1>(DbSet<TEntity1> set, Expression<Func<TEntity1, bool>> where,
        CancellationToken cancellationToken = default) where TEntity1 : BaseEntity
        => await DeleteAsync(set, await set.Where(where).ToListAsync(cancellationToken), cancellationToken);
```

Callback-style overloads (note: **no `CancellationToken` parameter and no
try/catch** in any of the four) — `InsertAsync<TResult>` sync-final
(`BaseCud.cs:347-358`):

```csharp
    public async Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity, bool>> existExpression,
        Func<TResult> exist, Func<TEntity> create, Func<TEntity?, TResult> final)
    {
        TEntity? entity = await _dbSet.FirstOrDefaultAsync(existExpression);
        if (entity is not null)
            return exist();

        TEntity newEntity = create();
        return await InsertAsync(newEntity)
            ? final(newEntity)
            : final(null);
    }
```

`InsertAsync<TResult>` async-final (`BaseCud.cs:360-371`) differs only in
awaiting `final`:

```csharp
    public async Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity, bool>> existExpression,
        Func<TResult> exist, Func<TEntity> create, Func<TEntity?, Task<TResult>> final)
    {
        TEntity? entity = await _dbSet.FirstOrDefaultAsync(existExpression);
        if (entity is not null)
            return exist();

        TEntity newEntity = create();
        return await InsertAsync(newEntity)
            ? await final(newEntity)
            : await final(null);
    }
```

`UpdateAsync<TResult>` async-final (`BaseCud.cs:373-385`) and sync-final
(`BaseCud.cs:387-398`):

```csharp
    public async Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound,
        Func<TEntity?, Task<TResult>> final,
        Func<TEntity, TEntity> update)
    {
        TEntity? entity = await _dbSet.FindAsync(id);
        if (entity is null)
            return notFound();

        TEntity updateEntity = update(entity);
        return await final(await UpdateAsync(updateEntity)
            ? updateEntity
            : null);
    }
```

```csharp
    public async Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound, Func<TEntity?, TResult> final,
        Func<TEntity, TEntity> update)
    {
        TEntity? entity = await _dbSet.FindAsync(id);
        if (entity is null)
            return notFound();

        TEntity updateEntity = update(entity);
        return final(await UpdateAsync(updateEntity)
            ? updateEntity
            : null);
    }
```

### 3.6 Evidence answers

- **Which exceptions are caught and what is returned?** Every `bool` CUD
  helper, `SaveAsync` and `CommitAsync` catch bare `Exception` (no type
  filter), call `logger.LogError(ex, "Exception in …")`, and return `false`
  (e.g. `BaseCud.cs:140-144, 162-167, 255-259, 270-274, 286-290, 301-305,
  321-325, 336-340`). The callback overloads catch **nothing** — exceptions
  from `FindAsync`/`FirstOrDefaultAsync`/consumer callbacks propagate. The
  two `ExecuteInTransactionAsync` overloads rethrow after rollback
  (`BaseCud.cs:87-91, 112-116`); the generic one additionally throws
  `InvalidOperationException` when `CommitAsync` returns `false`
  (`BaseCud.cs:107-109`).
- **`OperationCanceledException` swallowed?** **Yes, by the bool paths.**
  There is no `OperationCanceledException` literal anywhere in `Src/`
  (grep: 0 hits); because the catch is unfiltered `Exception`, a cancelled
  `SaveChangesAsync` inside e.g. `InsertAsync` is logged and turned into
  `return false`. In `ExecuteInTransactionAsync` it is not swallowed by the
  catch (rollback + `throw;`), but it is still caught by
  `TryRollbackAsync`'s `catch (Exception ex)` only for the rollback attempt
  itself (`BaseCud.cs:125-128`, logs a warning).
- **Does any CUD method call `SaveChanges` internally? Inside a transaction?**
  Yes: each private helper returns `await SaveAsync(...)`, and `SaveAsync`
  calls `context.SaveChangesAsync` (`BaseCud.cs:138`) **unless** a
  transaction is active, in which case it short-circuits (`:133-134`, see
  §3.4). `CommitAsync` always calls `SaveChangesAsync` itself (`:151`).
  Consequence of the `> 0` comparison: a no-change save returns `false`
  even though nothing failed (`SaveAsync` `:138`; same shape in
  `CommitAsync` `:151,160` — the transaction is still committed and
  `_autoSave` restored before `saved` is returned).
- **Tracked vs detached update:** the single-entity path sets
  `context.Entry(entity).State = EntityState.Modified;` **and** calls
  `set.Update(entity);` back-to-back (`BaseCud.cs:282-283`); the list path
  calls only `set.UpdateRange(entities)` (`:298`). No partial/property-level
  updates exist — `Update` marks the whole entity modified. A tracked entity
  passed to `UpdateAsync` therefore goes through the same full-entity path;
  `Entry(entity)` attaches detached instances implicitly via `State`.
  `UpdatedOn` is never set by the library (§2).
- **Concurrency token?** None (§2; grep 0 hits).
- **`CreateExecutionStrategy` / retry policy with transactions?** None
  (grep for `CreateExecutionStrategy`/`executionStrategy`/`ExecutionStrategy`:
  0 hits). `BeginTransactionAsync` calls
  `context.Database.BeginTransactionAsync(...)` directly
  (`BaseCud.cs:60-62`); `ExecuteInTransactionAsync` does not wrap the work
  in an execution strategy.
- **`AddAsync` used, and why?** Yes — `await set.AddAsync(entity,
  cancellationToken)` (`BaseCud.cs:252`) and `AddRangeAsync` (`:267`). No
  comment in the code states a reason; factually it is the only insert
  primitive used (the synchronous `Add`/`AddRange` are never called). Note
  `IFluentCud.AddAsync` is a different member that maps to
  `IBaseCud.InsertAsync` (`FluentCud.cs:14-21`).
- **Public API exposing `IQueryable`/`Expression`?** Yes, extensively:
  every query extension takes/returns `IQueryable<T>` (§4);
  `SpecificationEvaluator.GetQuery` takes and returns `IQueryable<T>`
  (`SpecificationEvaluator.cs:8-10`); `ISpecification<T>` exposes
  `Expression<...>` criteria/includes/orderings (`ISpecification.cs:12-32`);
  `DeleteAsync(Expression<...>)` and callback `InsertAsync<TResult>(Expression<...>
  existExpression, ...)` are on both CUD interfaces (`IBaseCud.cs:19,64,67`;
  `IFluentCud.cs:39`). No CUD member returns an `IQueryable`.
- **`SaveChanges` overridden or interceptor used?** **No** — in library code.
  Grep over `Src/DDD.BaseModels` finds no `SaveChangesInterceptor`, no
  interceptor registration, and no `DbContext` subclass. Auditing
  (`CreatedOn`/`UpdatedOn`) is not stamped anywhere; soft delete does not
  exist to intercept; events are dispatched only via the explicit
  `BeforeSaveChanges` helper a consumer calls from their own
  `SaveChangesAsync` override (`Pipeline.cs:5-21`), or via fluent
  `DispatchEvent*`. `Pipeline.cs` clears events **before** dispatching
  (`Pipeline.cs:16-20`).

## 4. EF Core extensions

Counting method (audit-defined, applied uniformly): call sites = lines in
`Src/**/*.cs` matching `.Name(` or `Name(` for the method, excluding the
declaration line and `///` doc lines. `T` = in `Src/Test`, `L` = in library.
Has-tests = exercised (directly or transitively) by at least one `[Fact]`.

| Namespace | Class | Signature | Purpose | Usages (T+L) | Tests? |
|---|---|---|---|---|---|
| `DDD.BaseModels.Service` | `QueryExtension` | `IQueryable<T> ToPagination<T>(this IQueryable<T> query, int page, int pageSize)` | Skip/Take paging | 1T | Yes (`QueryTests.cs:120`) |
| ″ | ″ | `Task<PaginationResult<T>> ToPaginationAsync<T>(this IQueryable<T> query, int page, int pageSize, CancellationToken ct = default)` | Count + page in one call | 1T | Yes |
| ″ | ″ | `IQueryable<T> WhereIf<T>(this IQueryable<T> query, bool condition, Expression<Func<T,bool>> predicate)` | Conditional `Where` | 2T | Yes |
| ″ | ″ | `IQueryable<T> OrderByIf<T,TKey>(this IQueryable<T> query, bool condition, Expression<Func<T,TKey>> keySelector, bool descending = false)` | Conditional ordering | 1T | Yes (true branch only) |
| ″ | ″ | `IQueryable<T> WhereContains<T>(this IQueryable<T> query, Expression<Func<T,string>> propertySelector, string? keyword)` | `string.Contains` filter built by expression rewriting | 2T | Yes |
| ″ | ″ | `IQueryable<T> WhereIn<T,TKey>(this IQueryable<T> query, Expression<Func<T,TKey>> propertySelector, IEnumerable<TKey>? values)` | `IN`-style filter built by expression rewriting | 1T | Yes |
| ″ | `PaginationExtension` | `PaginationResult<ToResult> FromPagination<FromResult,ToResult>(this PaginationResult<FromResult> res, IEnumerable<ToResult> items)` | Re-wrap items, keep counts | 1T | Yes |
| ″ | ″ | `PaginationResult<ToResult> FromPagination<...>(this PaginationResult<FromResult> res, List<ToResult> items)` | Same, `List` overload | 0 | No direct (the `IEnumerable` overload is the one called) |
| ″ | ″ | `PaginationResult<TResult> ToPagination<TResult>(this IEnumerable<TResult> items, int itemsCount, int pageSize)` | Build `PaginationResult` from items+count | 1T + 1L | Yes |
| ″ | ″ | `int PageCount(this int itemsCount, int pageSize)` | `Ceiling(count/pageSize)`; `1` if `pageSize <= 0` | 0T direct + 1L | Indirect only (via `ToPagination` tests) |
| `DDD.BaseModels` | `PipelineExtensions` | `Task BeforeSaveChanges(this DbContext dbContext, IDomainEventDispatcher dispatcher, CancellationToken ct)` | Dispatch+clear tracked aggregate events (§2.5) | 1T | Yes |
| `DDD.BaseModels.Service` | `DtoFactory` | `DtoBuilder<T> ToDtoBuilder<T>(this T aggregate) where T : AggregateRootBase` | DTO builder entry point (not EF) | 3T | Yes |
| ″ | `TypeBuilderExtensions` | `void DefinePropertyWithBackingField(this TypeBuilder typeBuilder, string propertyName, Type propertyType)` | Reflection.Emit property (not EF) | 0T + 3L | Indirect (via `BuildType` test) |
| `DDD.BaseModels` | `DddConfig` | `IServiceCollection AddDDDBaseServices(this IServiceCollection services)` | DI registration (§4.2) | 0 in `.cs` | **No** |
| ″ | ″ | `void ConfigDDDEvents(this IServiceCollection services, Assembly assembly)` | DI registration (§4.2) | 0 in `.cs` | **No** |

Related non-extension query API (included because it applies
includes/filters to an `IQueryable`, in the spirit of this section):
`SpecificationEvaluator.GetQuery<T>(IQueryable<T>, ISpecification<T>)`
(`Service/Specification/SpecificationEvaluator.cs:8`) — 1T usage, tested for
criteria/order/paging only; its `Includes`/`IncludeStrings` branches have no
test call sites.

No extension in the library touches model building or query filters:
`HasQueryFilter` grep = 0 hits; the only `HasConversion` in the repo is in
the test fixture's mapping (§5). Full bodies of the five most-used
extensions (tie at 3 calls: `ToDtoBuilder`, `DefinePropertyWithBackingField`;
2 calls: `WhereIf`, `WhereContains`, `ToPagination` on `IEnumerable`) plus
the `DbContext`-touching `BeforeSaveChanges` follow. Line refs are to the
declaring files.

`DtoFactory` (`Service/Dto/Factory.cs`, full):

```csharp
namespace DDD.BaseModels.Service;

public static class DtoFactory
{
    public static DtoBuilder<T> ToDtoBuilder<T>(this T aggregate) where T : AggregateRootBase
        => new DtoBuilder<T>(aggregate);
}
```

`QueryExtension.WhereIf` (`QueryExtension.cs:57-61`):

```csharp
        public static IQueryable<T> WhereIf<T>(
            this IQueryable<T> query,
            bool condition,
            Expression<Func<T, bool>> predicate)
            => condition ? query.Where(predicate) : query;
```

`QueryExtension.WhereContains` (`QueryExtension.cs:95-112`):

```csharp
        public static IQueryable<T> WhereContains<T>(
            this IQueryable<T> query,
            Expression<Func<T, string>> propertySelector,
            string? keyword)
        {
            if (string.IsNullOrWhiteSpace(keyword))
                return query;

            var param = propertySelector.Parameters.First();
            var body = Expression.Call(
                propertySelector.Body,
                typeof(string).GetMethod("Contains", new[] { typeof(string) })!,
                Expression.Constant(keyword)
            );

            var lambda = Expression.Lambda<Func<T, bool>>(body, param);
            return query.Where(lambda);
        }
```

`PaginationExtension.ToPagination` on `IEnumerable<TResult>` (`Pagination.cs:13-14`):

```csharp
    public static PaginationResult<TResult> ToPagination<TResult>(this IEnumerable<TResult> items, int itemsCount, int pageSize)
        => new(itemsCount.PageCount(pageSize), itemsCount, items);
```

`TypeBuilderExtensions.DefinePropertyWithBackingField` (`Service/Dto/Builder.cs:156-186`;
repetitive IL blocks trimmed with `// ...`):

```csharp
    public static void DefinePropertyWithBackingField(this TypeBuilder typeBuilder, string propertyName,
        Type propertyType)
    {
        var fieldBuilder = typeBuilder.DefineField($"_{propertyName}", propertyType, FieldAttributes.Private);

        var propBuilder = typeBuilder.DefineProperty(propertyName, PropertyAttributes.HasDefault, propertyType, null);

        // Getter
        var getter = typeBuilder.DefineMethod($"get_{propertyName}",
            MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            propertyType, Type.EmptyTypes);

        var getterIL = getter.GetILGenerator();
        getterIL.Emit(OpCodes.Ldarg_0);
        getterIL.Emit(OpCodes.Ldfld, fieldBuilder);
        getterIL.Emit(OpCodes.Ret);

        // Setter
        // ...
        var setterIL = setter.GetILGenerator();
        setterIL.Emit(OpCodes.Ldarg_0);
        setterIL.Emit(OpCodes.Ldarg_1);
        setterIL.Emit(OpCodes.Stfld, fieldBuilder);
        setterIL.Emit(OpCodes.Ret);

        propBuilder.SetGetMethod(getter);
        propBuilder.SetSetMethod(setter);
    }
```

`PipelineExtensions.BeforeSaveChanges` — the only extension taking a
`DbContext` (`Event/Pipeline.cs`, full):

```csharp
namespace DDD.BaseModels;

public static class PipelineExtensions
{
    public static async Task BeforeSaveChanges(this DbContext dbContext, IDomainEventDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var entitiesWithEvents = dbContext.ChangeTracker
            .Entries<AggregateRootBase>()
            .Where(e => e.Entity.Events.Any())
            .Select(e => e.Entity)
            .ToList();

        var allEvents = entitiesWithEvents.SelectMany(e => e.Events).ToList();

        foreach (var entity in entitiesWithEvents)
            entity.ClearEvents();

        if (allEvents.Any())
            await dispatcher.DispatchAsync(allEvents, cancellationToken);
    }
}
```

For completeness, the sync/async paging pair and the evaluator core
(`QueryExtension.cs:19-21,32-47`; `SpecificationEvaluator.cs:13-35`, trimmed):

```csharp
        public static IQueryable<T> ToPagination<T>(this IQueryable<T> query, int page, int pageSize)
            => query.Skip(page * pageSize)
                    .Take(pageSize);
```

```csharp
        public static async Task<PaginationResult<T>> ToPaginationAsync<T>(
            this IQueryable<T> query,
            int page,
            int pageSize,
            CancellationToken cancellationToken = default)
        {
            var count = await query.CountAsync(cancellationToken);

            var result = (page == 0 && pageSize == 0)
                ? await query.ToListAsync(cancellationToken)
                : await query.Skip(page * pageSize)
                             .Take(pageSize)
                             .ToListAsync(cancellationToken);

            return result.ToPagination(count, pageSize);
        }
```

```csharp
        var query = inputQuery;
        // ...
        if (spec.Criteria is not null)
            query = query.Where(spec.Criteria);
        // ...
        query = spec.Includes.Aggregate(query, (current, include) => current.Include(include));
        // ...
        query = spec.IncludeStrings.Aggregate(query, (current, include) => current.Include(include));
        // ...
        if (spec.OrderBy is not null)
            query = query.OrderBy(spec.OrderBy);
        else if (spec.OrderByDescending is not null)
            query = query.OrderByDescending(spec.OrderByDescending);
        // ...
        if (spec.IsPagingEnabled)
            query = query.Skip(spec.Skip!.Value).Take(spec.Take!.Value);

        return query;
```

### 4.1 Registration helpers (`Config.cs`, full bodies)

```csharp
using System.Reflection;
using DDD.BaseModels.Service;
using Microsoft.Extensions.DependencyInjection;

namespace DDD.BaseModels;

public static class DddConfig
{
    public static IServiceCollection AddDDDBaseServices(this IServiceCollection services)
    {
        services.AddScoped(typeof(IBaseCud<,>), typeof(BaseCud<,>));
        services.AddScoped(typeof(IFluentCud<,>), typeof(FluentCud<,>));

        return services;
    }

    public static void ConfigDDDEvents(this IServiceCollection services,Assembly  assembly)
    {
        // Base
        services.AddSingleton<IDomainEventDispatcher, DomainEventDispatcher>();

        // Config events
        services.AddDomainEventHandlers(assembly);
    }

    static IServiceCollection AddDomainEventHandlers(this IServiceCollection services, Assembly assembly)
    {
        // Find all closed generic implementations of IDomainEventHandler<T>
        var handlers = assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false })
            .SelectMany(t => t.GetInterfaces(), (t, i) => new { Handler = t, Interface = i })
            .Where(x =>
                x.Interface.IsGenericType &&
                x.Interface.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>))
            .ToList();

        foreach (var h in handlers)
            services.AddScoped(h.Interface, h.Handler);
        return services;
    }
}
```

Facts: the consumer's `DbContext` is **not** registered here (must be
registered by the consumer); event handlers are registered **Scoped**, the
dispatcher **Singleton**; no other `AddXxx` helpers exist in the library.
These helpers have **zero call sites in `.cs`** — the tests register the
dispatcher/handler manually instead (`TestInfrastructure.cs:113-117`), and
`AddDDDBaseServices` is exercised only in README prose.

## 5. Usage patterns

There are no sample/consumer apps in the repo (§1); all real call sites are
in `Src/Test`. Five representative ones follow (verbatim, trimmed only by
omitting surrounding test boilerplate).

1. **Classic insert + transaction** (`Test/Cud/BaseCudTests.cs:175-187`) —
   deferred until commit:

```csharp
        await cud.BeginTransactionAsync();
        await cud.InsertAsync(new Sample { Name = "a", Value = 1 });
        await cud.InsertAsync(new Sample { Name = "b", Value = 2 });
        var committed = await cud.CommitAsync();

        Assert.True(committed);
        Assert.Equal(2, await db.Context.Samples.CountAsync());
```

2. **Callback-style `InsertAsync<TResult>`** (`BaseCudTests.cs:110-118`) —
   existence check, create factory, final selector:

```csharp
        var result = await cud.InsertAsync(
            existExpression: s => s.Name == "dup",
            exist: () => "exists",
            create: () => new Sample { Name = "dup", Value = 1 },
            final: created => created is null ? "inserted-null" : "inserted");

        Assert.Equal("inserted", result);
        Assert.Equal(1, await db.Context.Samples.CountAsync());
```

3. **Callback-style `UpdateAsync<TResult>`** (`BaseCudTests.cs:145-153`):

```csharp
        var result = await cud.UpdateAsync(
            id: entity.Id,
            notFound: () => "notfound",
            final: updated => updated is null ? "update-failed" : "updated",
            update: e =>
            {
                e.Value = 99;
                return e;
            });
```

Note `id: entity.Id` passes an `EntityId` where the parameter is typed
`object` (as in every id-based delete/update call site in the tests, e.g.
`BaseCudTests.cs:70`).

4. **Fluent CUD with event dispatch inside `ExecuteInTransactionAsync`**
   (`Test/Cud/FluentCudTests.cs:168-180`):

```csharp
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
```

5. **Consumer-side wiring the library assumes** — the only `DbContext`
   mapping example in the repo (`Test/Infrastructure/TestInfrastructure.cs:59-73`),
   plus the pipeline call a consumer makes from `SaveChangesAsync`
   (`Test/Events/EventTests.cs:33-40`):

```csharp
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var entityIdConverter = new ValueConverter<EntityId, Guid>(
            id => id.Value,
            value => EntityId.Create(value));

        modelBuilder.Entity<Sample>(builder =>
        {
            builder.HasKey(s => s.Id);
            builder.Property(s => s.Id)
                .HasConversion(entityIdConverter)
                .ValueGeneratedNever();
            builder.Ignore(s => s.Events);
        });
    }
```

```csharp
            var sample = new Sample { Name = "before-save" };
            sample.Raise(new SampleEvent { SampleId = sample.Id });
            db.Context.Samples.Add(sample);

            await db.Context.BeforeSaveChanges(dispatcher, CancellationToken.None);

            Assert.Equal(1, SampleEventHandler.CallCount);
            Assert.Empty(sample.Events); // events cleared after dispatch
```

CQRS/mediator: **none.** Grep for `MediatR`, `IRequest`, `IRequestHandler`
over all `.cs`/`.csproj` returns 0 hits; there is no command-handler usage
of this library anywhere in the repo.

## 6. Tests

- One test project: `Test` (xUnit 2.9.2 + `xunit.runner.visualstudio` 2.8.2,
  `Microsoft.NET.Test.Sdk` 17.12.0, `coverlet.collector` 6.0.2 — collector
  referenced, but no coverage run was performed for this audit).
- Database approach: **EF Core Sqlite in-memory** (`DataSource=:memory:`,
  connection kept open per test, `EnsureCreated()` —
  `TestInfrastructure.cs:98-108`). No Testcontainers, no mocking library
  (hand-rolled static counters on `SampleEventHandler`,
  `TestInfrastructure.cs:32-49`); tests run sequentially
  (`DisableTestParallelization`, `Src/Test/AssemblyInfo.cs:5`). Internal
  types are tested directly via `InternalsVisibleTo`.
- Count per area (`[Fact]` count; no `[Theory]` anywhere):

| Area (folder/class) | Tests |
|---|---|
| CUD classic (`Cud/BaseCudTests.cs`) | 25 |
| CUD fluent (`Cud/FluentCudTests.cs`) | 13 |
| Domain (`Domain/DomainTests.cs`: EntityId 6, ValueObject 3, AggregateRoot 2) | 11 |
| Query (`Query/QueryTests.cs`) | 10 |
| DTO (`Dto/DtoTest.cs`) | 3 |
| Events (`Events/EventTests.cs`) | 2 |
| **Total** | **64** |

- Public types/members with **no** tests (grep-verified): `DddConfig`
  (`AddDDDBaseServices`, `ConfigDDDEvents`, `AddDomainEventHandlers` — 0 test
  call sites); the eight non-interface `BaseCud<...>` generic methods
  (`BaseCud.cs:190-244`); `DtoBuilder.BuildList`/`BuildTypeList`/
  `ApplyProfile` (single-profile) and `DtoProfileRegistry.RegisterProfile<T>`
  direct call (only `RegisterProfilesFromAssembly` is used);
  `PaginationExtension.FromPagination(... List<ToResult>)` overload and
  direct `PageCount(int,int)` call; `QueryExtension.ToPaginationAsync`
  `page==0 && pageSize==0` branch, `WhereIn` null/empty branch,
  `OrderByIf` `condition:false` branch; `SpecificationEvaluator` includes
  (lambda + string) and ascending-order branches; `BaseEntity`/
  `IAggregateRoot` only exercised indirectly via `Sample`/`TestAggregate`
  fixtures (no dedicated test class); dispatcher with zero handlers for an
  event type. `DtoTest.cs` also uses `Newtonsoft.Json` without a direct
  package reference (arrives transitively via `Microsoft.NET.Test.Sdk`,
  per `AGENTS.md:54-56`).

Exact run results (this machine, from `DDD.BaseModels/`):

```text
$ dotnet build DDD.BaseModels.sln
Build succeeded. 8 Warning(s), 0 Error(s)  (Time Elapsed 00:00:01.82)
```

Warnings: repeated `NU1900` (unreachable private NuGet source
`nexus.onorbitx.local`, environmental — restore still succeeds from cache)
and 3× `CS8603 Possible null reference return` in
`Src/Test/Dto/DtoTest.cs(26,31)`, `(58,31)`, `(139,31)`. Build also prints
that the produced package is missing a readme.

```text
$ dotnet test DDD.BaseModels.sln
Passed!  - Failed: 0, Passed: 64, Skipped: 0, Total: 64, Duration: 1 s - Test.dll (net8.0)
```

No failures. (Note: `AGENTS.md:72` says "45 passed on clean `main`" — stale;
the suite is 64 tests today.)

## 7. Build and quality settings

| Item | State |
|---|---|
| `Directory.Build.props` | **Absent** (searched repo-wide) |
| `Directory.Packages.props` | **Absent** — no Central Package Management (§1) |
| `global.json` | **Absent** — no SDK pin; any SDK supporting `net8.0` |
| `.editorconfig` | **Absent** |
| `packages.lock.json` | **Absent** |
| Nullable / ImplicitUsings | `enable` / `enable` in **both** projects |
| Warnings-as-errors | Not set anywhere (`TreatWarningsAsErrors` absent) — off |
| Analyzers | None referenced (`AnalysisLevel`, `EnforceCodeStyleInBuild` absent) |
| XML documentation generation | Not set (`GenerateDocumentationFile` absent; default off) — though many public members carry hand-written `///` docs |
| `IsPackable` | `false` for `Test`; library packs via `GeneratePackageOnBuild` (§1) |
| README | **Two copies**: repo-root `README.md` and `DDD.BaseModels/README.md` (~19.8 KB each). They differ by one hunk at line ~160: root uses `.DispatchEvent(condition, true: () => ..., false: () => ...)` named arguments that do not match `IFluentCudOperation`'s parameter names (`whenTrue`/`whenFalse`, `IFluentCud.cs:88-89`); the nested copy uses positional args |
| CHANGELOG | **Absent** |
| `docs/` | Absent before this report (this report is its first file) |
| Samples | None (no sample app; §5) |
| CI | **None** — no `.github/` workflows, no pipeline YAML found |
| Docker | None |

## 8. Public API inventory

All public types of the library project (26). `Used elsewhere?` = grep over
`Src/**/*.cs` for references outside the declaring file (docs/README prose
excluded). "†" marks types whose **name** appears nowhere else in `.cs`
outside their defining file (their members may still be used).

Namespace `DDD.BaseModels`:

| Type | Kind | One-line description | Used elsewhere? |
|---|---|---|---|
| `DddConfig` | static class (`Config.cs:7`) | DI registration helpers (§4.1) | † methods: 0 call sites in `.cs` |
| `BaseEntity` | class (`Models/BaseEntity.cs:3`) | Entity base: `Id`, `CreatedOn`, `UpdatedOn` | Yes |
| `EntityId` | class (`Models/EntityId.cs:3`) | Strongly-typed `Guid` id (§2.2) | Yes |
| `ValueObject<T>` | abstract class (`Models/ValueObject.cs:3`) | Equality by components (§2.3) | Yes |
| `IAggregateRoot` | interface (`Models/IAggregateRoot.cs:3`) | `Events` + `ClearEvents()` | † only the `AggregateRootBase` implementation references it |
| `AggregateRootBase` | abstract class (`Models/AggregateRootBase.cs:3`) | `BaseEntity` + event buffer + `AddEvent` | Yes |
| `IDomainEvent` | interface (`Models/IDomainEvent.cs:3`) | Marker + `CreatedOn` | Yes |
| `IDomainEventHandler<T>` | interface (`Event/DomainEvent.cs:3`) | `HandleAsync(T, ct)` | Yes |
| `IDomainEventDispatcher` | interface (`Event/DomainEvent.cs:8`) | `DispatchAsync(events, ct)` | Yes |
| `DomainEventDispatcher` | class (`Event/DomainEventDispatcher.cs:5`) | Scoped reflective dispatch via `dynamic` | Yes (DI + tests) |
| `PipelineExtensions` | static class (`Event/Pipeline.cs:3`) | `BeforeSaveChanges` extension | † name only; method used 1× in tests |

Namespace `DDD.BaseModels.Service` (all `Service/*` files flatten to this
single namespace — subfolders add no sub-namespace):

| Type | Kind | One-line description | Used elsewhere? |
|---|---|---|---|
| `IBaseCud<TContext,TEntity>` | interface (`Service/Base/IBaseCud.cs:3`) | Classic CUD + transactions (§3.1) | Yes |
| `IFluentCud<TContext,TEntity>` | interface (`Service/Base/IFluentCud.cs:18`) | Fluent CUD + transactions (§3.2) | Yes |
| `IFluentCudOperation<TContext,TEntity>` | interface (`IFluentCud.cs:82`) | Awaitable op + `DispatchEvent*` chain | Yes |
| `CudTransactionOptions` | sealed record (`Service/Base/CudTransactionOptions.cs:19`) | Optional `IsolationLevel` (+ `Default`) | Yes |
| `QueryExtension` | static class (`Service/Base/QueryExtension.cs:9`) | `IQueryable` helpers (§4) | † name only; methods used in tests |
| `PaginationResult<TResult>` | record (`Service/Pagination/Pagination.cs:3`) | `(PageCount, ItemsCount, Items)` | Yes |
| `PaginationExtension` | static class (`Pagination.cs:5`) | `FromPagination`/`ToPagination`/`PageCount` | † name only; methods used |
| `ISpecification<T>` | interface (`Service/Specification/ISpecification.cs:7`) | Criteria/includes/order/paging (§3.2) | Yes (via `BaseSpecification`) |
| `BaseSpecification<T>` | abstract class (`Service/Specification/BaseSpecification.cs:7`) | Protected builders for a specification | Yes (test subclass) |
| `SpecificationEvaluator` | static class (`Service/Specification/SpecificationEvaluator.cs:6`) | Applies a specification to an `IQueryable` | Yes (1 test call) |
| `DtoBuilder<T>` | class (`Service/Dto/Builder.cs:8`) | Dynamic DTO dict/type builder for aggregates | Yes |
| `TypeBuilderExtensions` | static class (`Service/Dto/Builder.cs:154`) | `DefinePropertyWithBackingField` (Emit) | † 0 uses outside `Builder.cs` (3 internal) |
| `DtoFactory` | static class (`Service/Dto/Factory.cs:3`) | `ToDtoBuilder` extension | Yes (via extension calls) |
| `DtoProfile<T>` | abstract class (`Service/Dto/Profile.cs:3`) | `Configure(DtoBuilder<T>)` profile | Yes |
| `DtoProfileRegistry` | static class (`Service/Dto/Registry.cs:5`) | Static profile registry + assembly scan | Yes |

Non-public (for completeness): `BaseCud<,>`, `FluentCud<,>`,
`FluentCudOperation<,>` are `internal` (exposed to tests via
`<InternalsVisibleTo Include="Test" />`). The test project adds its own
public fixture types (`Sample`, `SampleEvent`, `SampleEventHandler`,
`TestDbContext`, `TestDb`, `DbHelper`, test classes) — not library API.

## 9. Smells I noticed

Facts first; ≤15 bullets.

- **Unfiltered `catch (Exception)` swallows cancellation in all `bool` CUD
  paths** — `BaseCud.cs:140,162,255,270,286,301,321,336`: a cancelled
  `SaveChangesAsync` becomes `return false`, indistinguishable from a
  database failure to the caller.
- **Callback overloads break the library's own error contract** —
  `BaseCud.cs:347-398`: no try/catch and no `CancellationToken` parameter,
  while every `bool` sibling catches and returns `false`. Exceptions from
  EF queries or consumer delegates propagate here but not there.
- **`SaveAsync`/`CommitAsync` report `false` when nothing changed** —
  `BaseCud.cs:138,151` compare `SaveChangesAsync(...) > 0`; in a
  transaction `SaveAsync` returns `true` without saving (`:133-134`), so at
  face value the same call means different things inside/outside a
  transaction, and an empty transaction "commits" yet returns `false`.
- **Single-update does redundant work, list-update doesn't** —
  `BaseCud.cs:282-283` sets `Entry(entity).State = Modified` **and** calls
  `set.Update(entity)`; `:298` (`UpdateRange`) does no state assignment.
- **`DeleteAsync(object id)` ignores the token on lookup and accepts any
  object** — `BaseCud.cs:308-310` calls `set.FindAsync(id)` with no
  cancellation token (the expression-delete at `:343-345` does pass one to
  `ToListAsync` but loads all matching entities into memory via
  `Where(...).ToListAsync(...)` + `RemoveRange` rather than a set-based
  delete).
- **`CommitAsync`'s catch can mask the original error** — `BaseCud.cs:162-166`
  awaits `RollbackAsync(cancellationToken)` (with the possibly-cancelled
  token) inside the catch; `RollbackAsync` (`:170-182`) has no try/catch, so
  a rollback failure throws instead of returning `false`.
- **Fluent events fire before the transaction commits** —
  `FluentCud.cs:154-160` dispatches after each op; the docs admit this
  (`IFluentCud.cs:63,71`). A later rollback/commit-failure cannot un-dispatch
  them; combined with `PipelineExtensions.BeforeSaveChanges` (§4) the same
  logical event can be dispatched twice (also warned in `AGENTS.md:175-176`).
- **`BaseCud` owns disposal of a context it did not create** —
  `BaseCud.cs:38` disposes the injected `TContext`; `FluentCud.DisposeAsync`
  (`FluentCud.cs:52-56`) cascades into it. Disposing a CUD service therefore
  disposes the (DI-scoped, possibly shared) `DbContext` for its owner.
- **Eight public methods exist off-interface** — `BaseCud.cs:190-244`
  (`InsertAsync<TEntity1>` etc.) are not on `IBaseCud`, have zero call sites,
  and are reachable only through the internal concrete type.
- **Identity is mutable** — `EntityId.Value` has a public setter
  (`EntityId.cs:5`), so a persisted entity's key can be changed after the
  fact; `ValueObject<T>.GetHashCode` (`ValueObject.cs:23-26`) uses
  seedless `Aggregate`, which throws `InvalidOperationException` for a
  component-less value object.
- **`DtoBuilder` leaks ignore-state across items** — `Builder.cs:118-123`
  permanently adds conditional ignores to `_ignoredProps` during
  `BuildFrom`, so `BuildList` results depend on item order; `BuildType`
  (`Builder.cs:88-96`) ignores `_conditionalIgnores` entirely, so the
  dictionary and typed shapes can disagree.
- **`DtoProfileRegistry` is an unsynchronized append-only static** —
  `Registry.cs:7,9-19,21-39`: no locking, no de-duplication on repeated
  `RegisterProfilesFromAssembly` calls, no way to clear.
- **Event dispatch is all-or-nothing and events are pre-cleared** —
  `Pipeline.cs:16-20` clears events before dispatching, and
  `DomainEventDispatcher.cs:17-19` awaits handlers sequentially via
  `dynamic` with no per-handler catch: one throwing handler prevents the
  remaining handlers/events, and the cleared events are lost.
- **Paging metadata edge cases** — `QueryExtension.cs:40-46` treats
  `page==0 && pageSize==0` as "return all", but `Pagination.cs:16-19` maps
  `pageSize <= 0` to `PageCount = 1`, so an unbounded result reports
  `PageCount 1` with the true `ItemsCount`; negative `page`/`pageSize` are
  not validated anywhere.
- **Two READMEs, one wrong example** — root `README.md` (~line 163) shows
  `.DispatchEvent(condition, true: ..., false: ...)`; no such parameter
  names exist on `IFluentCudOperation` (`IFluentCud.cs:88-89`
  `whenTrue`/`whenFalse`). The nested README copy is the correct one (§7).

## 10. Things I could not determine

- **Who consumes this library, and is v1.9.0 actually published?** The repo
  contains no consumer app, no publish workflow/CI, and no feed URL; whether
  `DDD.BaseModels 1.9.0` exists on nuget.org or a private feed (the build's
  NU1900 source `nexus.onorbitx.local` hints at an internal feed, but that
  is machine-local config, not repo content) is **unclear**.
- **Which README is canonical?** Root vs `DDD.BaseModels/README.md` differ
  in the fluent-dispatch example (§7); the repo gives no indication which
  one ships in the package (the build warns the package has no readme at
  all).
- **Why is `Microsoft.EntityFrameworkCore.Relational` a direct dependency?**
  It is referenced in the `.csproj` (§1) but no code in `Src/` uses a
  Relational-only API beyond `IDbContextTransaction`/`Database` (which the
  core package also provides) — rationale **unclear**.
- **Intended EF providers beyond SQLite:** tests run only on SQLite
  in-memory; isolation levels are passed through to the provider
  (`CudTransactionOptions.cs:24-26` warns some levels are unsupported per
  provider). Whether SQL Server/Postgres/etc. are supported/supported-tested
  is **unclear** from the repo.
- **Who sets `CreatedOn`/`UpdatedOn` in real consumers?** The library never
  assigns them (§2/§3.6); whether consumers stamp them manually, via
  interceptors of their own, or leave them default is **unclear** (no
  consumer code in repo).
- **What runtime type must `object id` be?** Tests pass `EntityId`;
  `FindAsync(object)` behaviour depends on the consumer's key mapping
  (§5). Whether `Guid` ids also work with a given mapping is **unclear**.
- **Is bare `dotnet format` expected to pass?** `AGENTS.md:74-76` states it
  currently fails on unmodified `main` (whitespace in `QueryExtension.cs`,
  `DtoTest.cs`); not re-run for this audit, so the current state is
  **unclear** (only build/test were run, §6).
- **Versioning policy behind 1.8.0 → 1.9.0** (semver vs ad-hoc) and whether
  the public API surface is frozen at 26 types: no CHANGELOG or policy doc
  exists — **unclear**.
