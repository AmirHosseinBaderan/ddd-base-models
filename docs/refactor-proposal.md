# Refactor proposal — `DDD.BaseModels` 2.0

Status: **approved with amendments** (incorporated below). Nothing in this
proposal is implemented yet; Stage 2 execution has not started.
Phase 0 (safety net + confirmed bugs) is done and released as 1.10.0; this
document designs everything after it.

Inputs: `docs/audit-report.md`, `AGENTS.md`, `.agents/skills/`, Phase 0
commits on `main` (1.10.0).

Owner decisions (amendments incorporated; open items in §6):

- Consumers: assumed owner's own projects only (no consumer list in repo). (§6 Q1, open)
- Breaking changes only in a new major **2.0.0**. 1.x stays a **single package**
  and keeps behavior-compatible APIs; Phase 3 adds `[Obsolete(..., false)]`
  attributes only (no re-implementation). (§6 Q2, open)
- Target frameworks: `net8.0;net10.0`, EF Core per TFM — `net8.0` on EF Core
  8.0.x, `net10.0` on EF Core 10.0.x (§1.1, §6 resolved).
- `EntityId` stays a class wrapping `Guid`. Phase 0 already made `Value`
  init-only and added typed-key overloads; no `Entity<TId>` generic, no struct.
- Out of scope: Specification redesign, outbox, multi-tenancy, a MediatR
  behavior package, `Dto*` redesign (Phase 5 smells only).

---

## 1. Target structure

### 1.1 Projects and dependency direction

```text
DDD.BaseModels                      (core, no EF reference)
  deps: Microsoft.Extensions.DependencyInjection.Abstractions
        Microsoft.Extensions.Logging.Abstractions
  contains: domain building blocks, Result/Error, IUnitOfWork,
            ITransactionRunner, IRepository<T>, domain events + dispatcher,
            ISpecification<T> + BaseSpecification<T>, Pagination (pure sync
            helpers), QueryExtension sync members, Dto*, registration (core)

        ▲
        │ ProjectReference
DDD.BaseModels.EntityFrameworkCore  (EF adapter)
  deps: DDD.BaseModels, Microsoft.EntityFrameworkCore,
        Microsoft.EntityFrameworkCore.Relational (kept — see below)
  contains: EF implementations of IUnitOfWork / ITransactionRunner /
            IRepository<T> / CrudService, DddSaveChangesInterceptor,
            SpecificationEvaluator, AsyncQueryExtension (CountAsync/
            ToListAsync helpers), AddDddInterceptors,
            ConfigureDddConventions, AddDddEntityFramework<TContext>()

        ▲
        │ (tests only)
Test                                (references both, multi-targets
                                     net8.0;net10.0, SQLite in-memory)
```

Rules:

- `TContext : DbContext` appears only in the EF adapter project. Application
  abstractions (`IUnitOfWork`, `ITransactionRunner`, `IRepository<T>`) never
  mention a context type.
- Core depends only on DI/logging abstractions beyond the BCL — explicitly
  referenced by the core `.csproj`, not inherited transitively from EF Core.
  `Microsoft.Extensions.Logging.Abstractions` is dropped from core in
  Phase 4 if nothing in core uses it after the EF move (grep-verified there).
- Never a mediator reference anywhere. CQRS consumers wire handlers to
  `IRepository`/`ITransactionRunner` themselves; plain service-layer and
  minimal-API consumers call the same abstractions directly.
- Two NuGet packages with lockstep versions: `DDD.BaseModels` and
  `DDD.BaseModels.EntityFrameworkCore` (from 2.0.0; 1.x is a single package —
  §1.3). A consumer that never touches EF references only the core package.
- **Core is EF-free, verified mechanically:** anything calling EF APIs moves
  to the adapter — `SpecificationEvaluator` (uses `Include`),
  `ToPaginationAsync`, and every `CountAsync`/`ToListAsync` helper. Core keeps
  `ISpecification<T>`, `BaseSpecification<T>`, `PaginationResult<T>` and the
  pure helpers (`PageCount`, `FromPagination`, sync `QueryExtension` members,
  sync `ToPagination`). CI greps core sources for
  `Microsoft.EntityFrameworkCore` and expects 0 hits.
- **EF Core versions are per-TFM** in Central Package Management (conditioned
  `PackageVersion` entries): `net8.0` → EF Core 8.0.x, `net10.0` → EF Core
  10.0.x (latest 10.0.x patch at execution time; Sqlite test entries split
  the same way). Library code is restricted to the API subset common to
  EF Core 8 and 10. `Test` multi-targets `net8.0;net10.0` so both lines run.
- `Microsoft.EntityFrameworkCore.Relational` is **kept** in the EF adapter
  (isolation-level transaction overloads, execution strategy, relational
  helpers). Phase 4 verifies by removing it in a scratch build, recording
  the compile errors, then restoring it — evidence kept with the PR notes.

### 1.2 Namespaces

| Project | Namespace | Types |
|---|---|---|
| Core | `DDD.BaseModels` | `BaseEntity`, `EntityId`, `ValueObject<T>`, `IAggregateRoot`, `AggregateRootBase`, `IDomainEvent`, `IAuditable`, `ISoftDeletable`, `IHasConcurrencyToken` (all unchanged from today) |
| Core | `DDD.BaseModels` | `ErrorKind`, `Error`, `Result`, `Result<T>` |
| Core | `DDD.BaseModels.Application` | `IUnitOfWork`, `ITransactionRunner`, `TransactionOptions`, `IRepository<TAggregate>` |
| Core | `DDD.BaseModels.Events` (new types only) | dispatcher contracts stay in `DDD.BaseModels` (`IDomainEventHandler<T>`, `IDomainEventDispatcher`, `DomainEventDispatcher`) to avoid breaking existing `using` directives; no new namespace churn for existing types |
| Core | `DDD.BaseModels.Service` | `ISpecification<T>`, `BaseSpecification<T>`, `PaginationResult<TResult>`, `PaginationExtension` (pure helpers), sync `QueryExtension` members (`WhereIf`, `OrderByIf`, `WhereContains`, `WhereIn`, sync `ToPagination`), `DtoBuilder<T>`, `DtoFactory`, `DtoProfile<T>`, `DtoProfileRegistry`, `TypeBuilderExtensions` |
| EF adapter | `DDD.BaseModels.EntityFrameworkCore` | EF implementations of the §2.2–2.4 abstractions, `DddSaveChangesInterceptor`, `DddEntityFrameworkOptions`, `AddDddInterceptors`, `ConfigureDddConventions`, soft-delete filter helper, `AddDddEntityFramework<TContext>()`, bulk extensions specific to `DbSet<T>` |
| EF adapter | `DDD.BaseModels.Service` | `SpecificationEvaluator` and `AsyncQueryExtension` (the `CountAsync`/`ToListAsync` helpers incl. `ToPaginationAsync`) — EF-API types that keep today's namespace so existing `using` directives keep discovering them; plus compat-only `IBaseCud<,>`, `IFluentCud<,>`, `IFluentCudOperation<,>`, `CudTransactionOptions`, `PipelineExtensions` — `[Obsolete]` attributes in Phase 3, removed in 2.0 |

The current single `QueryExtension` class splits along the EF boundary:
sync members stay in core `QueryExtension`; `ToPaginationAsync` moves to
`AsyncQueryExtension` in the EF adapter (same `DDD.BaseModels.Service`
namespace, so `using` directives do not change; the class rename is a 2.0
source break listed in §3.2).

### 1.3 Release strategy and 1.x compatibility path

**1.x is a single package.** Phases 1–3 ship as 1.x from a maintenance
branch (`release/1.x`, cut from the 1.10.0 commit). After each 1.x phase,
`release/1.x` is **merged** into the 2.0 line (`main`) — never cherry-picked —
so Phases 1 and 2 are part of 2.0 history. Phases 4–6 happen on the 2.0 line.
No type moves between
packages inside a 1.x release: through Phase 3 everything — new
abstractions, EF implementations, and the existing API — lives in the one
`DDD.BaseModels` project/assembly (the "EF adapter" code of §1.1 exists as
namespaces/code regions within it until Phase 4). Everything that exists in
1.10.0 keeps compiling and behaving as documented in 1.10.0 (including the
Phase 0 fixes).

**2.0 happens on a `2.0` branch.** Phase 4 (project/package split), Phase 5
(low-priority smells) and Phase 6 (release prep) run there and ship as
`2.0.0-preview.*` builds before the stable `2.0.0`. The package split, type
moves, and member deletions in §1.4/§3 happen only in 2.0 — never in a 1.x
release. Integration between the branches is by merge only (above).

- `[Obsolete("Use X instead", false)]` attributes are added in Phase 3 to the
  members in the migration table (§3) marked "obsolete", with a localized
  `#pragma warning disable CS0618, DDDOBS001, DDDOBS002, DDDOBS003` inside the legacy implementations
  (`BaseCud`, `FluentCud`, `PipelineExtensions`, `DddConfig` and their
  internal call sites) and a scoped `NoWarn` for the legacy test folders —
  `TreatWarningsAsErrors` is not weakened globally. Attributes only:
  the existing implementations are **not** re-implemented in Phase 3; they
  keep their exact 1.10.0 behavior until deletion in 2.0, protected by the
  existing regression suite (§5).
- `1.x` consumers who never migrate get compiler warnings from their first
  1.x upgrade after Phase 3, and each warning names its replacement.

### 1.4 What breaks in 2.0.0, exactly

1. The `[Obsolete]` members in §3 marked "removed in 2.0" are deleted:
   all of `IBaseCud`/`IFluentCud` classic+fluent surface, callback overloads,
   `object`-id overloads, `PipelineExtensions.BeforeSaveChanges`,
   `DddConfig` helpers, and the implicit-save semantics themselves.
2. Package split (2.0 only, Phase 4 on the `2.0` branch): consumers must
   reference `DDD.BaseModels.EntityFrameworkCore` for anything EF-backed
   (today one package is enough). Mitigation: migration guide + a 1.x-era
   README note; no silent break — a missing package is a compile error
   naming the missing type, not a runtime behavior change. Types keep their
   namespaces across the split where §1.2 says so.
3. Event timing changes with the new mechanism (§2.6): fluent
   `DispatchEvent*` and `BeforeSaveChanges` no longer exist to be misused.
4. `QueryExtension` split: `ToPaginationAsync` moves to `AsyncQueryExtension`
   in the EF adapter (same namespace; §1.2). `SpecificationEvaluator` moves
   to the EF adapter project (same namespace/type name).

Not breaking in 2.0: domain types (`BaseEntity`, `EntityId` conversions,
`ValueObject<T>`, `AggregateRootBase`), `IDomainEvent*` contracts,
specification/pagination/DTO namespaces and behavior. EF Core follows the
consumer's package graph as today; the EF adapter keeps its
`Microsoft.EntityFrameworkCore.Relational` reference (verified Phase 4).

---

## 2. Proposed public API (signatures only)

Design principles: small composable abstractions; expected business outcomes
as `Result`/`Error`; unexpected failures as exceptions; no bare `bool`;
no hidden deferred-save state; every convenience explicitly named.

### 2.1 Result and Error

```csharp
namespace DDD.BaseModels;

public enum ErrorKind { Failure, NotFound, Validation, Conflict, Unauthorized }

public sealed record Error(
    ErrorKind Kind,
    string Code,
    string Message,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null)
{
    public static Error NotFound(string code, string message);
    public static Error Validation(string code, string message,
        IReadOnlyDictionary<string, string[]>? fieldErrors = null);
    public static Error Conflict(string code, string message);
    public static Error Unauthorized(string code, string message);
    public static Error Failure(string code, string message);
}

public sealed class Result
{
    public bool IsSuccess { get; }
    public Error? Error { get; }
    public static Result Success();
    public static Result Failure(Error error);
}

public sealed class Result<T>
{
    public bool IsSuccess { get; }
    public T? Value { get; }
    public Error? Error { get; }
    public static Result<T> Success(T value);
    public static Result<T> Failure(Error error);
    // implicit conversion from T? Deliberately NOT provided: success is explicit.
}
```

Kinds map mechanically to HTTP in consumers (`NotFound→404`, `Validation→422`,
`Conflict→409`, `Unauthorized→401`, `Failure→500`). The library itself has no
HTTP layer. No implicit `T → Result<T>` operators — `Result.Success(x)` is
one word longer and unambiguous at every call site.

Existing `PaginationResult<TResult>` is untouched (it is a data shape, not an
error result).

### 2.2 Unit of work and transactions

```csharp
namespace DDD.BaseModels.Application;

/// <summary>Persists pending changes. Throws on failure (incl. cancellation);
/// there is no bool and no swallowed exception.
/// Inside an active transaction this saves but never dispatches domain
/// events; dispatch happens only after the outermost commit, or after a
/// successful save outside any transaction (§2.6).</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Drains the scoped pending-event queue only (no tracker rescan)
    /// — the retry/manual path after a post-commit handler failure. No-op
    /// while a transaction is active; throws DomainEventDispatchException on
    /// handler failure.</summary>
    Task DispatchPendingEventsAsync(CancellationToken cancellationToken = default);
}

public sealed record TransactionOptions
{
    public IsolationLevel? IsolationLevel { get; init; }   // System.Data
    public static TransactionOptions Default { get; }
}

/// <summary>
/// Runs work inside a transaction. Binding rules (EF adapter implementation):
/// (a) If a transaction is already active (Database.CurrentTransaction is not
///     null), run the work directly — no execution strategy, no commit or
///     rollback ownership, and never any event dispatch: the outermost
///     owner's commit (or a later non-transactional save) is the dispatch point.
///     In join mode the runner neither rolls back nor clears the tracker on a
///     failed Result or exception: the failed Result is returned to the outer
///     owner and exceptions propagate untouched; rollback/tracker decisions
///     belong to the outermost owner (rule (e) applies only to runner-owned
///     transactions).
/// (b) Otherwise the whole unit — begin transaction, work,
///     SaveChangesAsync, commit — runs inside ONE
///     context.Database.CreateExecutionStrategy().ExecuteAsync(...) call, so
///     retrying providers (e.g. SQL Server) can retry begin+commit together.
/// (c) Retry ordering (binding): inside the single strategy delegate, each
///     attempt clears the ChangeTracker and the pending snapshot, begins the
///     transaction, runs the work, saves, commits; on failure it disposes
///     the transaction (rollback), then clears tracker and snapshot, then
///     rethrows. Event dispatch happens strictly AFTER the strategy call
///     returns, outside the delegate, so a retry can never dispatch twice.
///     Consequence: the work delegate must create/track its aggregates inside
///     the delegate on every attempt (entities captured from outside would be
///     detached by the clear and silently not saved).
/// (d) The runner always calls SaveChangesAsync after the work succeeds
///     (and before commit) — work never saves implicitly itself; a failed
///     Result from the work rolls back without saving.
/// (e) When the work throws or returns a failed Result, the runner rolls
///     back AND clears the ChangeTracker (detaching tracked changes so a
///     later save cannot resurrect them — the BaseCud.RollbackAsync
///     behavior since Phase 0).
/// - An empty transaction commits successfully.
/// - Domain events dispatch only after the outermost successful commit (§2.6).
/// </summary>
public interface ITransactionRunner
{
    Task<Result> ExecuteAsync(
        Func<CancellationToken, Task<Result>> work,
        TransactionOptions? options = null,
        CancellationToken cancellationToken = default);

    Task<Result<T>> ExecuteAsync<T>(
        Func<CancellationToken, Task<Result<T>>> work,
        TransactionOptions? options = null,
        CancellationToken cancellationToken = default);
}
```

No `_autoSave`, no `BeginTransactionAsync`/`CommitAsync` pair to forget, no
service-held transaction state. Scoped lifetime still applies (the EF
implementation is bound to the scoped `DbContext`), but correctness no longer
depends on it.

### 2.3 Repository (write side only)

```csharp
namespace DDD.BaseModels.Application;

public interface IRepository<TAggregate> where TAggregate : AggregateRootBase
{
    Task<TAggregate?> GetAsync(EntityId id, CancellationToken cancellationToken = default);
    void Add(TAggregate aggregate);
    void Remove(TAggregate aggregate);
    // Deliberately absent: no Update (tracked mutations persist via IUnitOfWork),
    // no IQueryable (queries belong in specifications/handlers over DbSet),
    // no Save (no implicit flushing).
}
```

Aggregates with rich invariants expose their own narrow repository
(`IOrderRepository : IRepository<Order>` plus invariant-specific methods) —
the base contract stays at three members. `GetAsync` returns `null` for
missing ids; callers map that to `Error.NotFound(...)` or throw per their
layer's convention.

### 2.4 Convenience CUD service (simple CRUD entities only)

For entities without rich behavior, one explicit service in the EF adapter
(registered per entity type; interface itself carries no `TContext`):

```csharp
namespace DDD.BaseModels.Application;   // interface, EF-free
public interface ICrudService<TEntity> where TEntity : BaseEntity
{
    Task<Result<TEntity>> AddAndSaveAsync(TEntity entity, CancellationToken ct = default);
    Task<Result<int>> AddRangeAndSaveAsync(IEnumerable<TEntity> entities, CancellationToken ct = default);

    // Tracked update: entity must already be tracked by the context.
    // Mutate the tracked instance, then call this. Throws InvalidOperationException
    // if the instance is detached (use UpdateDetachedAndSaveAsync instead).
    Task<Result> UpdateAndSaveAsync(TEntity entity, CancellationToken ct = default);

    // Detached update: attaches and marks the whole entity modified
    // (full-row overwrite). Clearly named; never the default path.
    // Honors IHasConcurrencyToken when present.
    Task<Result> UpdateDetachedAndSaveAsync(TEntity entity, CancellationToken ct = default);

    Task<Result<int>> DeleteAndSaveAsync(EntityId id, CancellationToken ct = default);       // NotFound if missing
    Task<Result<int>> DeleteAndSaveAsync(TEntity entity, CancellationToken ct = default);
    Task<Result<int>> DeleteRangeAndSaveAsync(IEnumerable<TEntity> entities, CancellationToken ct = default);
}
```

Semantics: every method saves explicitly (the `AndSave` suffix is the
contract — there is no non-saving variant to confuse with it). Expected
failures return `Result`: `NotFound` for a missing id and `Conflict` **only**
for `DbUpdateConcurrencyException`. Every other `DbUpdateException`
(unique-constraint violations included) propagates as an exception, as do
cancellation and provider failures. Bulk methods return affected-row
counts inside `Result<int>`.

### 2.5 Typed keys and callback obsolescence

- All id-based parameters are `EntityId`. `object id` overloads are obsolete
  in Phase 3 and removed in 2.0. `TContext` never appears outside the EF
  adapter.
- The four callback overloads (`InsertAsync<TResult>(existExpression, …)`,
  `UpdateAsync<TResult>(id, …)`) get `[Obsolete]` attributes in Phase 3
  (implementation untouched) and are removed in 2.0. The same logic as
  plain handler code:

```csharp
var existing = await db.Set<Order>().FirstOrDefaultAsync(o => o.Code == code, ct);
if (existing is not null)
    return Result.Failure(Error.Conflict("Order.DuplicateCode", "Code already exists."));

var order = new Order { Code = code };
repository.Add(order);
await unitOfWork.SaveChangesAsync(ct);
return Result.Success(order.Id);
```

### 2.6 Domain events: one mechanism, dispatched after commit

Today there are three dispatch entry points (manual, `BeforeSaveChanges`
pre-save, fluent pre-commit) and the same logical event can fire twice.
Proposed single mechanism:

- The EF `IUnitOfWork` keeps a **scoped pending-event queue** for the whole
  scope; the `ITransactionRunner` (EF adapter) drives it at commit time.
  The queue is keyed by event instance reference
  (`ReferenceEqualityComparer`): a snapshot adds only events not already
  queued, and each successfully dispatched event is removed from its
  aggregate and from the queue — repeated in-transaction saves therefore
  never queue the same event twice.
  Exact pipeline:
  - Events are **snapshotted before `SaveChanges`** (aggregates removed by
    the save are detached afterwards, so scanning the tracker after the
    save would lose their events) and enqueued with their aggregate.
  - Inside an active transaction `SaveChangesAsync` saves but never
    dispatches. If the save or the (outermost) commit fails, the snapshot
    is discarded, nothing dispatches, and the aggregates keep their events.
  - After a successful outermost commit — or a successful save outside any
    transaction — the snapshot is dispatched; each successfully dispatched
    event is removed from its aggregate and from the queue.
  - A joined runner (rule (a) in §2.2) **never dispatches**; only the
    outermost commit does.
  - On handler failure the remaining events stay in the scoped queue.
    `DispatchPendingEventsAsync` **drains only the queue** — it does not
    rescan the change tracker (that would dispatch events of unsaved
    aggregates). Events of an aggregate whose save failed stay on that
    aggregate and enter the queue on the next successful save. It throws
    `DomainEventDispatchException` on handler failure (`Committed` is always
    true because the queue is filled only after a successful save or
    commit), and it is a no-op while a transaction is active.
  - Events raised by handlers during a dispatch pass are **not** dispatched
    in the same pass. At pass end they are enqueued (for aggregates tracked
    by the unit of work's own context) and dispatched on the next drain or
    save. Only aggregates tracked by this unit of work's context are seen:
    handlers run in a fresh scope with their own `DbContext`, so events a
    handler raises on *its own* aggregates belong to that scope's unit of
    work, not this queue.
- Failure honesty (documented on the interfaces, no delivery guarantee):
  if a handler throws after commit, the commit stands (it is durable), the
  exception propagates to the caller of `SaveChangesAsync`/`ExecuteAsync`,
  and dispatch stops at the failing handler — handlers that already ran
  have run. Not-yet-dispatched events (including the failed one) are
  retained **in memory only** in the aggregates' buffers for a later retry
  in the same scope; if the process dies after commit they are lost.
  Callers own catching, logging and retrying (§6 resolved). A failure
  after a successful commit is thrown as the new public
  `DomainEventDispatchException` (core, `DDD.BaseModels` namespace):

  ```csharp
  public sealed class DomainEventDispatchException : Exception
  {
      /// <summary>Always true: this exception is only thrown after a
      /// successful commit/save. Callers must treat it as "data committed,
      /// side effects failed" and must not blindly retry the whole
      /// operation (the write already happened).</summary>
      public bool Committed => true;

      /// <summary>Events that were not delivered (the failing event first),
      /// still queued for DispatchPendingEventsAsync.</summary>
      public IReadOnlyList<IDomainEvent> UndeliveredEvents { get; }

      public DomainEventDispatchException(
          IReadOnlyList<IDomainEvent> undeliveredEvents, Exception innerException);
  }
  ```

  A real delivery guarantee would need a transactional outbox — future
  work, explicitly out of scope here.
- **Documentation duties** (XML docs on the new interfaces + README decision
  guide, Phase 2): handlers dispatched after commit run in a fresh DI scope
  with their own `DbContext` and transaction (they must not reuse the
  committing scope's context — the dispatcher always resolves handlers from
  a fresh scope); aggregates must be loaded inside the runner delegate;
  retry may re-run the whole delegate, so work must be repeatable. Calling
  `DbContext.SaveChangesAsync` directly bypasses `EfUnitOfWork`, so pending
  events are not dispatched until a later save through the unit of work.
  Mixing the legacy `IBaseCud` and the new unit of work in one scope is
  allowed but discouraged (two event-timing mechanisms, one shared tracker).
- `PipelineExtensions.BeforeSaveChanges` and fluent `DispatchEvent*` get
  `[Obsolete]` attributes in Phase 3 (legacy timing kept, warning text says
  so) and are removed in 2.0. Migration: delete the fluent chain / pipeline
  call; raise events on the aggregate and let the outermost commit (or a
  non-transactional save) dispatch them.
- Manual dispatch stays available via `IDomainEventDispatcher.DispatchAsync`
  for non-EF scenarios and tests.
- `DomainEventDispatcher` drops `dynamic`: per event type, a cached typed
  invoker (built once via a generic helper + `ConcurrentDictionary`) resolves
  `IEnumerable<IDomainEventHandler<T>>` from the scoped provider and calls
  `HandleAsync` with compile-time types. No `RuntimeBinderException` risk for
  handler visibility, no per-event reflection beyond the cache build.

### 2.7 Optional entity contracts + interceptor

```csharp
namespace DDD.BaseModels;

public interface IAuditable          // already satisfied by BaseEntity's fields
{
    DateTime CreatedOn { get; set; }
    DateTime? UpdatedOn { get; set; }
}

public interface ISoftDeletable
{
    bool IsDeleted { get; set; }
}

public interface IHasConcurrencyToken
{
    string? ConcurrencyToken { get; set; }
}
```

One opt-in EF interceptor implements all three; nothing happens unless the
consumer enables the options (and registers the interceptor):

```csharp
namespace DDD.BaseModels.EntityFrameworkCore;

public sealed class DddEntityFrameworkOptions
{
    public bool EnableAuditing { get; set; }        // default false
    public bool EnableSoftDelete { get; set; }      // default false
    public bool EnableConcurrencyToken { get; set; }// default false
}

public sealed class DddSaveChangesInterceptor(
    DddEntityFrameworkOptions options, TimeProvider timeProvider) : SaveChangesInterceptor
{
    // SavingChanges: stamp IAuditable (CreatedOn on Added, UpdatedOn on Modified,
    // UTC via TimeProvider); convert Deleted ISoftDeletable entries to Modified
    // with IsDeleted = true; rotate ConcurrencyToken on Modified.
}
```

Soft-delete filtering is model configuration, not interception:
`modelBuilder.ApplyDddSoftDeleteFilters()` (EF adapter extension, called
from `OnModelCreating`) adds `HasQueryFilter(e => !e.IsDeleted)` per
`ISoftDeletable` entity type. Model conventions live in
`ConfigureDddConventions` (§2.8). Concurrency conflicts surface as
`DbUpdateConcurrencyException` from `IUnitOfWork` (exception, per §2.2) and
are mapped to `ErrorKind.Conflict` by `ICrudService` — only that exception;
other `DbUpdateException`s propagate (§2.4). `BaseEntity` gains
`IAuditable` in Phase 2 (additive).

### 2.8 Developer experience: registration

`AddDddEntityFramework<TContext>()` **cannot** attach interceptors to the
consumer's `AddDbContext` — the consumer owns the `DbContextOptionsBuilder`.
The exact two-line setup is therefore:

```csharp
// Program.cs — idempotent service registration (TryAdd-based, safe to call twice)
builder.Services.AddDddBase(options =>
{
    options.ScanAssemblies(typeof(Program).Assembly);   // IDomainEventHandler<T> discovery
});

// Line 1: consumer's context, DDD interceptors attached via the provider-aware overload
builder.Services.AddDbContext<AppDbContext>((sp, o) => o.UseNpgsql(...).AddDddInterceptors(sp));
// Line 2: DDD services bound to that context (options consumed by line 1)
builder.Services.AddDddEntityFramework<AppDbContext>(options =>
{
    options.EnableAuditing = true;
    options.EnableSoftDelete = true;
});
```

```csharp
namespace DDD.BaseModels.EntityFrameworkCore;

/// <summary>Attaches DddSaveChangesInterceptor when any feature flag in the
/// registered DddEntityFrameworkOptions is on; a no-op otherwise. Resolves
/// options + TimeProvider from <paramref name="services"/> — both must be
/// singletons, and the interceptor itself is stateless/thread-safe because
/// DbContextOptions (and its interceptors) are cached and shared.</summary>
public static DbContextOptionsBuilder AddDddInterceptors(
    this DbContextOptionsBuilder builder, IServiceProvider services);

/// <summary>Model conventions for DDD types, called from the consumer's
/// ConfigureConventions override. Registers: the EntityId→Guid value
/// converter (keys are ValueGeneratedNever Guid columns), Ignore of
/// IAggregateRoot.Events, and IsConcurrencyToken() on every
/// IHasConcurrencyToken property.</summary>
public static ModelConfigurationBuilder ConfigureDddConventions(
    this ModelConfigurationBuilder configurationBuilder);
```

```csharp
// Consumer DbContext — one line for the conventions:
protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    => configurationBuilder.ConfigureDddConventions();
```

- `AddDddBase()` (core): singleton `IDomainEventDispatcher`, scoped handler
  registrations from scanned assemblies, `TimeProvider.System` if absent
  (`TryAddSingleton`): register a custom `TimeProvider` **before**
  `AddDddBase`, or it will not win.
  With no `ScanAssemblies` call it registers only the dispatcher (manual
  handler registration stays possible).
- `AddDddEntityFramework<TContext>()` (EF adapter): the
  `DddEntityFrameworkOptions` singleton (from the options lambda) plus scoped
  `IUnitOfWork`, `ITransactionRunner`, open-generic `IRepository<>` and
  `ICrudService<>` bound to `TContext`. It registers **services only** — the
  interceptor reaches the context through `AddDddInterceptors(sp)` above.
  Implementation note (Phase 2 ruling): Microsoft DI requires equal generic
  arity, so the open-generic registrations use arity-1 adapters
  (`EfRepository<>`, `EfCrudService<>`) delegating to the `TContext`-bound
  implementations, with a `DbContext → TContext` forwarding registration.
  Limitation: **one DDD EF context per service provider** — a second
  `AddDddEntityFramework<TOther>()` with a different `TContext` throws
  `InvalidOperationException` naming both contexts (Phase 3 fail-fast).
  The check must not depend on implementation class names: registration
  stores a marker singleton (e.g. `DddEfRegistration(Type ContextType)`) and
  the fail-fast probes that marker.
- All registration helpers are idempotent: repeated calls do not duplicate
  registrations (`TryAdd` + descriptor checks), unlike today's helpers.

Quickstart (handler style, no mediator required):

```csharp
public async Task<Result<Guid>> Handle(CreateOrder command, CancellationToken ct)
{
    // Aggregate created inside the delegate: retries (rule (c)) re-create it.
    return await runner.ExecuteAsync(token =>
    {
        var order = new Order(command.CustomerId);   // raises OrderCreatedEvent internally
        repository.Add(order);
        return Task.FromResult(Result.Success((Guid)order.Id));
    }, cancellationToken: ct);
    // runner saves + commits → OrderCreatedEvent dispatched → handlers run in a fresh scope
}
```

---

## 3. Migration table

"Today" = 1.10.0 semantics (Phase 0 applied). Phase 3 = `[Obsolete(..., false)]`
attribute added (implementation untouched); 2.0 = removed. The Status column
distinguishes **"Obsolete (removed in 2.0)"** — the member/type is deleted in
Phase 6 — from **"Moved (stays in 2.0)"** — the type keeps living in the EF
adapter project from Phase 4 onward and never enters the Phase 6 deletion batch.

### 3.1 Every `Task<bool>` API

| Old API | Meaning of `false` in 1.10.0 | New replacement | Status | Behavior difference |
|---|---|---|---|---|
| `IBaseCud.InsertAsync(entity/list)` | Exception caught + logged (cancellation propagates since Phase 0) | `ICrudService.AddAndSaveAsync` / `IRepository.Add` + `IUnitOfWork.SaveChangesAsync` | Obsolete (removed in 2.0) | Expected failures return `Result`; unexpected throw. No implicit save unless `AndSave`. |
| `IBaseCud.UpdateAsync(entity/list)` | Same (exception → false) | `ICrudService.UpdateAndSaveAsync` (tracked) / `UpdateDetachedAndSaveAsync`; or mutate tracked + `SaveChangesAsync` | Obsolete (removed in 2.0) | Detached full-row overwrite is opt-in by name; tracked path no longer calls `Update()`. |
| `IBaseCud.DeleteAsync(EntityId)` (Phase 0) / `(object)` | Same; missing id is also `false`→ now `true` post-Phase-0 zero-row rule (silent no-op) | `ICrudService.DeleteAndSaveAsync(EntityId)` | Obsolete Phase 3 (both), removed 2.0 | Missing id becomes `Error.NotFound` instead of silent success — visible behavior change, called out in release notes. |
| `IBaseCud.DeleteAsync(entity/list)` | Exception → false | `IRepository.Remove` + `SaveChangesAsync`; or `ICrudService.DeleteAndSaveAsync(entity)` | Obsolete (removed in 2.0) | As above. |
| `IBaseCud.DeleteAsync(Expression)` | Exception → false; loads entities then removes | `ICrudService.DeleteRangeAndSaveAsync` (loads) or Phase 5 `ExecuteDelete` wrappers | Obsolete (removed in 2.0) | Set-based delete only via explicitly named bulk APIs. |
| `IBaseCud.SaveAsync()` | Exception → false; zero-row → `true` (Phase 0) | `IUnitOfWork.SaveChangesAsync` | Obsolete (removed in 2.0) | Throws instead of false; dispatches pending events only outside a transaction (inside one it saves without dispatching, §2.6). |
| `IBaseCud.BeginTransactionAsync` (both) | `true` if joined/opened; failure throws (uncaught) | `ITransactionRunner.ExecuteAsync` | Obsolete (removed in 2.0) | No manual begin/commit pairing; join semantics preserved inside runner (rule (a), §2.2). |
| `IBaseCud.CommitAsync()` | Exception → false (rollback attempted); zero-row → `true` (Phase 0) | runner commit-on-success | Obsolete (removed in 2.0) | Commit failure throws (runner) or returns failed `Result` when work returns one; never false-means-3-things. |
| `IBaseCud.RollbackAsync()` | Throws only if EF rollback throws; state cleared in `finally` (Phase 0) | runner rollback-on-throw | Obsolete (removed in 2.0) | — |
| `IBaseCud.ExecuteInTransactionAsync(Func<Task<bool>>)` | `false` = work returned false (rolled back) **or** commit failed — indistinguishable | `ITransactionRunner.ExecuteAsync(Func<…, Task<Result>>)` | Obsolete (removed in 2.0) | Work-false and commit-failure are now distinct (failed Result vs exception). |
| `IBaseCud.ExecuteInTransactionAsync<TResult>` | Commit failure → `InvalidOperationException`; empty tx → result (Phase 0) | `ITransactionRunner.ExecuteAsync<T>` | Obsolete (removed in 2.0) | Commit failure throws the provider exception (wrapped by execution strategy), consistent with §2.2. |
| `IFluentCud.Add/Update/Delete…` + awaited `Task<bool>` | Same bool contract via wrapped `IBaseCud` | §2.3/§2.4 equivalents | Obsolete (removed in 2.0) | Fluent chaining goes away with its event-timing hazard. |
| `IFluentCudOperation.DispatchEvent*` | Fire after the CUD call, **before** commit; success-only except `Func<bool,…>` | Raise on aggregate; outermost runner commit (or non-transactional save) dispatches (§2.6) | Obsolete (removed in 2.0) | Events fire after commit only; cannot fire-then-rollback. |
| `IBaseCud.IsInTransaction` | Reflects service-held tx state | `context.Database.CurrentTransaction` in EF adapter; not on core abstractions | Obsolete (removed in 2.0) | No hidden state to reflect. |

### 3.2 Non-bool members

| Old member | New replacement | Status | Behavior difference |
|---|---|---|---|
| Callback `InsertAsync<TResult>(exist…)` / `UpdateAsync<TResult>(id…)` (all 4 + Phase 0 `EntityId` variants) | Plain code per §2.5 (query → `Result` → add/update → save) | Obsolete (removed in 2.0) | Exceptions already propagated in 1.10; no change until removal. |
| `object id` overloads (`DeleteAsync`, callback `UpdateAsync`) | `EntityId` overloads (shipped Phase 0) | Obsolete (removed in 2.0) | Typed at compile time. |
| `PipelineExtensions.BeforeSaveChanges` | UoW/runner post-commit dispatch (§2.6); `DispatchPendingEventsAsync` for retry/manual flows | Obsolete (removed in 2.0) | Dispatch after outermost commit / successful non-transactional save instead of before save; clear-after-success kept from Phase 0. |
| `DddConfig.AddDDDBaseServices()` | `AddDddEntityFramework<TContext>()` (+ `AddDddInterceptors(sp)` on the consumer's `AddDbContext`, §2.8) | Obsolete (removed in 2.0) | Also registers UoW/runner/repository/crud; idempotent. |
| `DddConfig.ConfigDDDEvents(assembly)` | `AddDddBase(o => o.ScanAssemblies(assembly))` | Obsolete (removed in 2.0) | Idempotent; assembly scan unchanged. |
| `EntityId.Value { get; set; }` | init-only was added in the unpublished 1.10.0 build; reverted to a setter on `release/1.x`, init-only kept for the 2.0 line only | Setter on 1.x; init-only in 2.0 | 1.10.0 was never published (not on nuget.org when checked), so no consumer break occurred; the 2.0 line re-applies init-only as part of the major bump. |
| `BaseCud`/`FluentCud` (internal) | Deleted with the classic/fluent API in 2.0 (Phase 4 split); new EF implementations behind core interfaces | Internal; removed 2.0 | No public surface. |
| `QueryExtension.ToPaginationAsync` | `AsyncQueryExtension.ToPaginationAsync` (EF adapter, same namespace) | Moved (stays in 2.0) | Class rename is a 2.0 source break; `using` unchanged. |
| `SpecificationEvaluator` | Same type/namespace in the EF adapter project | Moved (stays in 2.0) | Consumers must reference the EF package; core-only consumers lose the evaluator (it needs EF `Include`). |
| Eight off-interface `BaseCud<…>` generic methods | — | Delete in Phase 5 (zero usages) | Reachable only via `InternalsVisibleTo`. |

---

## 4. Phased plan (every phase builds and passes tests alone)

Branch model (§1.3): `release/1.x` cut from the 1.10.0 commit carries
Phases 1–3 (single package) and is **merged** into `main` (the 2.0 line)
after each phase — never cherry-picked, so Phases 1–2 are in 2.0 history.
Phases 4–6 happen on `main` (`2.0.0-preview.*` → `2.0.0`).

- **Phase 1 — new abstractions beside the old API (`release/1.x`, 1.x).**
  Add `Result`/`Error`, `IUnitOfWork`, `ITransactionRunner`,
  `TransactionOptions`, `IRepository<T>`, `ICrudService<TEntity>` interface,
  `IAuditable`/`ISoftDeletable`/`IHasConcurrencyToken`, `AddDddBase()` —
  all in the current single project, EF-free namespaces where possible
  (the assembly still references EF until Phase 4; tests prove the new
  types compile and behave with hand-written fakes). No changes to existing
  members. Also in this phase (build only): per-TFM EF Core central
  versions (§1.1) and `Test` multi-targeting `net8.0;net10.0`.
  Unit tests for `Result`/domain fakes.
- **Phase 2 — EF implementations + interceptors (`release/1.x`, 1.x).**
  EF implementations of §2.2–2.4 bound to `TContext`, in the same single
  project for now (adapter namespaces per §1.2); post-commit dispatch in
  UoW/runner per §2.6 rules; cached typed dispatcher invoker (replacing
  `dynamic`, used by both old and new paths); `DddSaveChangesInterceptor` +
  options; `AddDddEntityFramework<TContext>()`, `AddDddInterceptors(sp)`,
  `ConfigureDddConventions`; `BaseEntity : IAuditable`.
  Integration tests on SQLite per §5. Old `IBaseCud` implementation untouched
  except delegating dispatch to the new invoker.
- **Phase 3 — obsolete attributes only (`release/1.x`, 1.x).**
  `[Obsolete("Use X instead", false)]` on every §3 member, with localized
  `#pragma warning disable CS0618, DDDOBS001, DDDOBS002, DDDOBS003` in the legacy implementations
  (`BaseCud`, `FluentCud`, `PipelineExtensions`, `DddConfig`, internal call
  sites) and scoped `NoWarn` for legacy test folders; warnings-as-errors
  stays on globally. The old
  classic/fluent services are **not** re-implemented: implementations stay
  exactly as in 1.10.0 until deletion in 2.0, and the existing regression
  suite (91 tests at 1.10.0, growing) is the protection that their behavior
  is unchanged. No internal-usage migration is required by this phase.
- **Phase 4 — split projects + DX (`2.0` branch, previews).**
  Acceptance criteria include re-verifying the EF8/EF10 common API subset
  (interceptor signatures — `InterceptionResult<int>`; convention interfaces —
  `IPropertyAddedConvention`/`IModelInitializedConvention`; conversion
  configuration APIs — plural-builder `HaveConversion<T>`) on both EF lines
  after any version bump, with the full suite green per TFM.
  Create `DDD.BaseModels.EntityFrameworkCore`; move EF types there keeping
  namespaces (§1.2); core drops its EF reference (CI greps for
  `Microsoft.EntityFrameworkCore` under core sources = 0 hits);
  `Microsoft.EntityFrameworkCore.Relational` kept — verified by removing it
  in a scratch build and recording the compile errors (§1.1); README
  quickstart rewrite, decision guide (mediator / service-layer / minimal
  API / worker examples), one small `samples/` app; AGENTS.md + skills
  updated for the new layout.
  **Phase 4 acceptance criteria (all must hold, evidence reported):**
  (i) `grep -r "Microsoft.EntityFrameworkCore" <core project dir> --include=*.cs --include=*.csproj`
  returns 0 hits; (ii) `dotnet list DDD.BaseModels package --include-transitive`
  (and the same for `Test`) shows no `Microsoft.EntityFrameworkCore*` package;
  (iii) both libraries build clean on `net8.0` and `net10.0` (the EF8/EF10
  common-subset check); (iv) the Relational scratch-removal experiment's
  compile errors are recorded in `docs/phase4-notes.md` and the reference is
  restored; (v) all tests pass on both TFMs in both test projects, run twice,
  per-project counts summing to the pre-split total (no test lost or silently
  excluded); (vi) no new warnings outside the scoped pragmas.
- **Phase 5 — low-priority smells (§4.1, `2.0` branch), separate commits.**
- **Phase 6 — release prep (`2.0` branch).**
  Remove `[Obsolete]` members (§3; "Moved (stays in 2.0)" rows are never in this
  batch), delete the legacy test files' CS0618/DDDOBS pragmas with the legacy
  tests themselves, and delete the obsolete-list part of `ObsoleteApiTests`
  (the stays-in-2.0 reflection assertions remain — they still lock the 2.0
  public surface); ship `2.0.0-preview.*` then `2.0.0`;
  package README verified in both nupkgs, SourceLink + symbols verified,
  CHANGELOG migration notes, full XML docs on every new public member
  (closes the CS1591 debt: remove `CS1591` from `WarningsNotAsErrors`).

### 4.1 Phase 5 smell list (unchanged from audit/task)

- `ValueObject<T>.GetHashCode` seedless `Aggregate` throws on empty
  components → seeded combine (`HashCode`).
- `DtoBuilder`: conditional ignores leak across `BuildList` items;
  `BuildType` ignores conditional ignores → per-item evaluation.
- `DtoProfileRegistry`: unsynchronized append-only static → lock +
  de-duplication (or document single-threaded init + `Clear()` for tests).
- Paging: `page==0 && pageSize==0` returns all with `PageCount=1`;
  validate negatives (throw `ArgumentOutOfRangeException`).
- Delete-by-expression loads then `RemoveRange` → explicitly named
  `ExecuteDeleteAndSaveAsync`/`ExecuteUpdate…` wrappers (confirm names in
  Phase 5; no silent behavior swap in 1.x).
- `Microsoft.EntityFrameworkCore.Relational`: kept in the EF adapter
  (verified in Phase 4 by scratch-build removal + recorded compile errors).

---

## 5. Test plan

New tests per phase, mirroring existing folders (`Cud/`, `Domain/`,
`Events/`, `Query/`, `Dto/`, `Infrastructure/`), xUnit `[Fact]`, SQLite
in-memory, sequential execution, `SampleEventHandler.Reset()` discipline.

- **Domain unit:** `Result`/`Error` factories and kind mapping;
  `EntityId` init-only reflection lock (exists); `IAuditable` on
  `BaseEntity`; `ValueObject` empty-components hash (Phase 5).
- **EF integration (SQLite), per TFM** (`Test` multi-targets
  `net8.0;net10.0`): transaction commit persists all; rollback on
  exception and on failed `Result`, each followed by a `ChangeTracker`
  clear (a later save must not resurrect rolled-back changes — the
  Phase 0 `RollbackAsync` regression); join existing transaction (inner work
  does not commit and does not dispatch); empty transaction succeeds;
  isolation-level option is accepted inside a transaction (EF's SQLite
  transaction exposes no IsolationLevel getter, so passthrough to
  `BeginTransactionAsync(isolation, ct)` is verified by code inspection,
  not asserted at runtime);
  cancellation propagates through runner/UoW/crud and rolls back;
  concurrency conflict → `ErrorKind.Conflict` via crud service (and a
  plain `DbUpdateException` propagates, not mapped); soft-delete conversion
  + query filter excludes deleted rows; audit stamping (Added vs Modified,
  fixed `TimeProvider` clock); conventions (`EntityId→Guid` converter
  generates keys, `Events` ignored, concurrency token metadata present);
  **event timing rules (§2.6):** `SaveChangesAsync` inside a transaction
  dispatches nothing, outermost commit dispatches once, non-transactional
  save dispatches, joined runner dispatches nothing; snapshot-before-save
  keeps events of aggregates removed by the save; handler-raised events
  wait for the next pass; failing handler post-commit: commit stands,
  `DomainEventDispatchException` (Committed=true, undelivered events)
  surfaces, events retained in the scoped queue, retry via
  `DispatchPendingEventsAsync` in the same scope drains them;
  execution-strategy path — SQLite has no
  retrying strategy by default, so assert with a counting/failing-once
  strategy installed by replacing `IExecutionStrategyFactory` (replacing the
  `IExecutionStrategy` service alone has no effect on
  `CreateExecutionStrategy()`; the test double must also implement the sync
  `Execute` path, which EF 10 routes `EnsureCreated` DDL through) that the
  runner routes begin+work+save+commit through one `ExecuteAsync`, clears
  the `ChangeTracker` before the retry, and persists exactly once when the
  work re-creates its aggregate inside the delegate.
- **Phase 3 attribute regression:** no new implementations — the full
  pre-existing suite (91 tests at 1.10.0 plus Phase 1–2 additions) must pass
  unchanged with the `[Obsolete]` attributes in place; that green run is
  the evidence the old services' behavior did not move.
- **Registration:** `AddDddBase`/`AddDddEntityFramework` idempotency
  (register twice → single descriptors), the exact two-line
  `AddDbContext(...AddDddInterceptors(sp))` setup end-to-end (flags on →
  stamps happen; flags off → no interceptor attached), resolution
  end-to-end (extends the Phase 0 `ConfigTests` patterns).
- **Regression rule (unchanged):** red test first, then fix; widening runs
  build → area → full suite; new tests run twice (static-counter safety).

---

## 6. Resolved by owner amendment, and open questions

Resolved (incorporated above):

- **No `Guid` typed-key overloads.** `EntityId`-only; the implicit
  `Guid → EntityId` conversion already covers `Guid` call sites.
- **Lockstep package versions** for `DDD.BaseModels` and
  `DDD.BaseModels.EntityFrameworkCore` from 2.0.0.
- **Audit clock:** `TimeProvider` (UTC), auditing **default off** — the
  interceptor stamps only when `EnableAuditing` is opted in, so any manual
  consumer stamping today is unaffected unless they opt in.
- **Post-commit handler failure:** callers own catching, logging and retry
  (§2.6 retained-in-memory semantics). No library background retry.
- **EF versions:** per-TFM central versions — `net8.0` on EF Core 8.0.x,
  `net10.0` on EF Core 10.0.x, code restricted to the common API subset;
  `Test` multi-targets both TFMs (§1.1). `Microsoft.EntityFrameworkCore.Relational`
  stays in the EF adapter, verified by scratch-build removal (Phase 4).

Still open for the owner:

1. **Consumers:** confirmed "own projects only"? Any external consumer
   changes the Phase 3→4→6 pacing (obsolete window length).
2. **Breaking-change policy:** confirm "breaking only in 2.0.0" — including
   the note that Phase 0's `EntityId.Value` init-only was already a
   documented 1.10.0 source break per the explicit `EntityId` decision.

### Recommended cuts (for simplicity)

- Cut `DeletedOn`/deleted-by from `ISoftDeletable` — `IsDeleted` only;
  auditing beyond dates is consumer business.
- Removed (decided): the non-generic `ITransactionRunner.ExecuteAsync(Func<CancellationToken, Task>)`
  overload — only the two `Result`-returning forms exist (§2.2).
- Cut `Result<T>` implicit conversions and `Error` field-error dictionaries
  beyond `Validation` (no generic problem-details factory in the library).
- Cut bulk `ExecuteDelete/ExecuteUpdate` from the core Phase-2 surface;
  add only if Phase 5 shows a concrete need.
- Cut execution-strategy retry for plain `SaveChangesAsync` outside
  transactions — retry semantics belong to the runner, where re-running
  work is defined.
- No Specification redesign, no `Dto*` redesign, no outbox, no multi-tenancy,
  no mediator package — all confirmed out of scope unless a later phase
  proves a concrete need.

---

*End of proposal. Approved as amended; Stage 2 execution has not started.*
