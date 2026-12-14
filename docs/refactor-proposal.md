# Refactor proposal — `DDD.BaseModels` 2.0

Status: **awaiting owner approval.** Nothing in this proposal is implemented.
Phase 0 (safety net + confirmed bugs) is done and released as 1.10.0; this
document designs everything after it. Execution (Stage 2) starts only after
approval.

Inputs: `docs/audit-report.md`, `AGENTS.md`, `.agents/skills/`, Phase 0
commits on `main` (1.10.0).

Owner decisions adopted (defaults from the task, to be confirmed — see §6):

- Consumers: assumed owner's own projects only (no consumer list in repo).
- Breaking changes only in a new major **2.0.0**; 1.x keeps behavior-compatible
  APIs plus `[Obsolete(..., false)]` forwarders.
- Target frameworks: `net8.0;net10.0` (Phase 0 already multi-targets; see the
  EF Core version question in §6).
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
            Specification + evaluator, Pagination, Dto*, registration (core)

        ▲
        │ ProjectReference
DDD.BaseModels.EntityFrameworkCore  (EF adapter)
  deps: DDD.BaseModels, Microsoft.EntityFrameworkCore (+ .Relational if kept)
  contains: EF implementations of IUnitOfWork / ITransactionRunner /
            IRepository<T> / CrudService, DddSaveChangesInterceptor,
            query/bulk extensions over DbSet<T>, AddDddEntityFramework<TContext>()

        ▲
        │ (tests only)
Test                                (references both, SQLite in-memory)
```

Rules:

- `TContext : DbContext` appears only in the EF adapter project. Application
  abstractions (`IUnitOfWork`, `ITransactionRunner`, `IRepository<T>`) never
  mention a context type.
- Core depends only on DI/logging abstractions beyond the BCL — explicitly
  referenced by the core `.csproj`, not inherited transitively from EF Core.
- Never a mediator reference anywhere. CQRS consumers wire handlers to
  `IRepository`/`ITransactionRunner` themselves; plain service-layer and
  minimal-API consumers call the same abstractions directly.
- Two NuGet packages with lockstep versions: `DDD.BaseModels` and
  `DDD.BaseModels.EntityFrameworkCore`. A consumer that never touches EF
  references only the core package.

### 1.2 Namespaces

| Project | Namespace | Types |
|---|---|---|
| Core | `DDD.BaseModels` | `BaseEntity`, `EntityId`, `ValueObject<T>`, `IAggregateRoot`, `AggregateRootBase`, `IDomainEvent`, `IAuditable`, `ISoftDeletable`, `IHasConcurrencyToken` (all unchanged from today) |
| Core | `DDD.BaseModels` | `ErrorKind`, `Error`, `Result`, `Result<T>` |
| Core | `DDD.BaseModels.Application` | `IUnitOfWork`, `ITransactionRunner`, `TransactionOptions`, `IRepository<TAggregate>` |
| Core | `DDD.BaseModels.Events` (new types only) | dispatcher contracts stay in `DDD.BaseModels` (`IDomainEventHandler<T>`, `IDomainEventDispatcher`, `DomainEventDispatcher`) to avoid breaking existing `using` directives; no new namespace churn for existing types |
| Core | `DDD.BaseModels.Service` | `ISpecification<T>`, `BaseSpecification<T>`, `SpecificationEvaluator`, `PaginationResult<TResult>`, `PaginationExtension`, `DtoBuilder<T>`, `DtoFactory`, `DtoProfile<T>`, `DtoProfileRegistry`, `TypeBuilderExtensions` (unchanged namespaces — the Specification evaluator works on any `IQueryable<T>`, not EF-specific) |
| EF adapter | `DDD.BaseModels.EntityFrameworkCore` | EF implementations, `DddSaveChangesInterceptor`, `DddEntityFrameworkOptions`, bulk/query extensions specific to `DbSet<T>` |
| EF adapter | `DDD.BaseModels.Service` (compat only) | `IBaseCud<,>`, `IFluentCud<,>`, `IFluentCudOperation<,>`, `CudTransactionOptions`, `QueryExtension`, `PipelineExtensions` — kept for 1.x compat, `[Obsolete]` in Phase 3, removed in 2.0 |

### 1.3 1.x compatibility path (phases 1–3 ship as 1.x)

Until 2.0, everything that exists in 1.10.0 keeps compiling and behaving as
documented in 1.10.0 (including the Phase 0 fixes):

- `DDD.BaseModels.Service` types stay in the shipped package. In Phase 1–2
  they live side by side with the new abstractions in the same project; in
  Phase 4 they move to `DDD.BaseModels.EntityFrameworkCore` but keep their
  `DDD.BaseModels.Service` namespace, so a consumer who adds the EF package
  reference keeps compiling with no source change.
- `[Obsolete("Use X instead", false)]` is added in Phase 3 to the members in
  the migration table (§3) marked "obsolete". Forwarders keep working
  implementations (classic CUD keeps its bool/false-on-error contract in 1.x).
- `1.x` consumers who never migrate get compiler warnings from their first
  1.x upgrade after Phase 3, and each warning names its replacement.

### 1.4 What breaks in 2.0.0, exactly

1. The `[Obsolete]` members in §3 marked "removed in 2.0" are deleted:
   all of `IBaseCud`/`IFluentCud` classic+fluent surface, callback overloads,
   `object`-id overloads, `PipelineExtensions.BeforeSaveChanges`,
   `DddConfig` helpers, and the implicit-save semantics themselves.
2. Package split: consumers must reference `DDD.BaseModels.EntityFrameworkCore`
   for anything EF-backed (today one package is enough). Mitigation: the
   migration guide + a 1.x-era warning in the README; no silent break —
   a missing package is a compile error naming the missing type, not a
   runtime behavior change.
3. Event timing changes with the new mechanism (§2.6): fluent
   `DispatchEvent*` and `BeforeSaveChanges` no longer exist to be misused.
4. `Microsoft.EntityFrameworkCore.Relational` direct reference: removed if
   nothing needs it (Phase 5 verification); consumers who relied on it
   transitively must reference it directly.

Not breaking in 2.0: domain types (`BaseEntity`, `EntityId` conversions,
`ValueObject<T>`, `AggregateRootBase`), `IDomainEvent*` contracts,
specification/pagination/DTO namespaces and behavior.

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
/// there is no bool and no swallowed exception.</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

public sealed record TransactionOptions
{
    public IsolationLevel? IsolationLevel { get; init; }   // System.Data
    public static TransactionOptions Default { get; }
}

/// <summary>
/// Runs work inside a transaction.
/// - Joins the ambient transaction when one is already active (no nesting,
///   no commit ownership transfer).
/// - Commits when the work delegate completes; rolls back when it throws
///   or returns a failed Result.
/// - Wraps begin/commit in the provider execution strategy
///   (context.Database.CreateExecutionStrategy()) so retrying providers
///   (e.g. SQL Server) work; the work must be re-runnable under retry.
/// - An empty transaction commits successfully.
/// - Domain events collected from saved aggregates dispatch only after a
///   successful commit (§2.6).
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

    Task ExecuteAsync(
        Func<CancellationToken, Task> work,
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
failures return `Result` (`NotFound` for a missing id, `Conflict` for a
concurrency violation or unique-constraint failure where detectable);
unexpected failures (cancellation, provider down) throw. Bulk methods
return affected-row counts inside `Result<int>`.

### 2.5 Typed keys and callback obsolescence

- All id-based parameters are `EntityId`. `object id` overloads are obsolete
  in Phase 3 and removed in 2.0. `TContext` never appears outside the EF
  adapter.
- The four callback overloads (`InsertAsync<TResult>(existExpression, …)`,
  `UpdateAsync<TResult>(id, …)`) are `[Obsolete]` in Phase 3 with working
  forwarders in 1.x, removed in 2.0. The same logic as plain handler code:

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

- EF `IUnitOfWork.SaveChangesAsync` and `ITransactionRunner` (EF adapter)
  own the timing: collect events from tracked aggregates →
  `SaveChanges`/commit → **dispatch → clear**. Clearing happens only after
  successful dispatch (Phase 0 already fixed this half for
  `BeforeSaveChanges`).
- Guarantees, documented on the interfaces:
  - Events dispatch **only after a successful commit** (or successful
    non-transactional save). A rolled-back transaction dispatches nothing;
    the events stay on their aggregates.
  - If a handler throws after commit: the commit stands (it is durable),
    the exception propagates to the caller of `SaveChangesAsync` /
    `ExecuteAsync`, dispatch stops at the failing handler, and **all
    not-yet-dispatched events (including the failed one) are retained** on
    their aggregates for a later retry via `IUnitOfWork.SaveChangesAsync`
    or an explicit `DispatchPendingEventsAsync` (see below). Handlers must
    be idempotent — at-least-once delivery is inherent post-commit.
  - `IUnitOfWork` gains one more member for that retry path:
    `Task DispatchPendingEventsAsync(CancellationToken ct = default);`
    (EF adapter implementation; core contract).
- `PipelineExtensions.BeforeSaveChanges` and fluent `DispatchEvent*` become
  `[Obsolete]` forwarders in Phase 3 (legacy timing kept, warning text says
  so) and are removed in 2.0. Migration: delete the fluent chain / pipeline
  call; raise events on the aggregate and let the unit of work dispatch.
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
`modelBuilder.ApplyDddSoftDeleteFilters()` (EF adapter extension) adds
`HasQueryFilter(e => !e.IsDeleted)` per `ISoftDeletable` entity type.
Concurrency conflicts surface as `DbUpdateConcurrencyException` from
`IUnitOfWork` (exception, per §2.2) and are mapped to `ErrorKind.Conflict`
by `ICrudService`. `BaseEntity` gains `IAuditable` in Phase 2 (additive).

### 2.8 Developer experience: registration

```csharp
// Program.cs — the whole setup, idempotent (safe to call twice; TryAdd-based)
builder.Services.AddDddBase(options =>
{
    options.ScanAssemblies(typeof(Program).Assembly);   // IDomainEventHandler<T> discovery
});

builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(...));   // consumer's context
builder.Services.AddDddEntityFramework<AppDbContext>(options =>
{
    options.EnableAuditing = true;
    options.EnableSoftDelete = true;
});
```

- `AddDddBase()` (core): singleton `IDomainEventDispatcher`, scoped handler
  registrations from scanned assemblies, `TimeProvider` if absent.
  With no `ScanAssemblies` call it registers only the dispatcher (manual
  handler registration stays possible).
- `AddDddEntityFramework<TContext>()` (EF adapter): scoped `IUnitOfWork`,
  `ITransactionRunner`, open-generic `IRepository<>` and `ICrudService<>`
  bound to `TContext`, plus the interceptor registered against the context
  options when any feature flag is on.
- Both are idempotent: repeated calls do not duplicate registrations
  (`TryAdd` + descriptor checks), unlike today's helpers.

Quickstart (handler style, no mediator required):

```csharp
public async Task<Result<Guid>> Handle(CreateOrder command, CancellationToken ct)
{
    var order = new Order(command.CustomerId);   // raises OrderCreatedEvent internally
    return await runner.ExecuteAsync(async token =>
    {
        repository.Add(order);
        return Result.Success((Guid)order.Id);
    }, cancellationToken: ct);
    // commit → OrderCreatedEvent dispatched → handlers run in a fresh scope
}
```

---

## 3. Migration table

"Today" = 1.10.0 semantics (Phase 0 applied). Phase 3 = `[Obsolete(..., false)]`
forwarder ships; 2.0 = removed.

### 3.1 Every `Task<bool>` API

| Old API | Meaning of `false` in 1.10.0 | New replacement | Status | Behavior difference |
|---|---|---|---|---|
| `IBaseCud.InsertAsync(entity/list)` | Exception caught + logged (cancellation propagates since Phase 0) | `ICrudService.AddAndSaveAsync` / `IRepository.Add` + `IUnitOfWork.SaveChangesAsync` | Obsolete Phase 3, removed 2.0 | Expected failures return `Result`; unexpected throw. No implicit save unless `AndSave`. |
| `IBaseCud.UpdateAsync(entity/list)` | Same (exception → false) | `ICrudService.UpdateAndSaveAsync` (tracked) / `UpdateDetachedAndSaveAsync`; or mutate tracked + `SaveChangesAsync` | Obsolete Phase 3, removed 2.0 | Detached full-row overwrite is opt-in by name; tracked path no longer calls `Update()`. |
| `IBaseCud.DeleteAsync(EntityId)` (Phase 0) / `(object)` | Same; missing id is also `false`→ now `true` post-Phase-0 zero-row rule (silent no-op) | `ICrudService.DeleteAndSaveAsync(EntityId)` | Obsolete Phase 3 (both), removed 2.0 | Missing id becomes `Error.NotFound` instead of silent success — visible behavior change, called out in release notes. |
| `IBaseCud.DeleteAsync(entity/list)` | Exception → false | `IRepository.Remove` + `SaveChangesAsync`; or `ICrudService.DeleteAndSaveAsync(entity)` | Obsolete Phase 3, removed 2.0 | As above. |
| `IBaseCud.DeleteAsync(Expression)` | Exception → false; loads entities then removes | `ICrudService.DeleteRangeAndSaveAsync` (loads) or Phase 5 `ExecuteDelete` wrappers | Obsolete Phase 3, removed 2.0 | Set-based delete only via explicitly named bulk APIs. |
| `IBaseCud.SaveAsync()` | Exception → false; zero-row → `true` (Phase 0) | `IUnitOfWork.SaveChangesAsync` | Obsolete Phase 3, removed 2.0 | Throws instead of false; also dispatches pending events post-save. |
| `IBaseCud.BeginTransactionAsync` (both) | `true` if joined/opened; failure throws (uncught) | `ITransactionRunner.ExecuteAsync` | Obsolete Phase 3, removed 2.0 | No manual begin/commit pairing; join semantics preserved inside runner. |
| `IBaseCud.CommitAsync()` | Exception → false (rollback attempted); zero-row → `true` (Phase 0) | runner commit-on-success | Obsolete Phase 3, removed 2.0 | Commit failure throws (runner) or returns failed `Result` when work returns one; never false-means-3-things. |
| `IBaseCud.RollbackAsync()` | Throws only if EF rollback throws; state cleared in `finally` (Phase 0) | runner rollback-on-throw | Obsolete Phase 3, removed 2.0 | — |
| `IBaseCud.ExecuteInTransactionAsync(Func<Task<bool>>)` | `false` = work returned false (rolled back) **or** commit failed — indistinguishable | `ITransactionRunner.ExecuteAsync(Func<…, Task<Result>>)` | Obsolete Phase 3, removed 2.0 | Work-false and commit-failure are now distinct (failed Result vs exception). |
| `IBaseCud.ExecuteInTransactionAsync<TResult>` | Commit failure → `InvalidOperationException`; empty tx → result (Phase 0) | `ITransactionRunner.ExecuteAsync<T>` | Obsolete Phase 3, removed 2.0 | Commit failure throws the provider exception (wrapped by execution strategy), consistent with §2.2. |
| `IFluentCud.Add/Update/Delete…` + awaited `Task<bool>` | Same bool contract via wrapped `IBaseCud` | §2.3/§2.4 equivalents | Obsolete Phase 3, removed 2.0 | Fluent chaining goes away with its event-timing hazard. |
| `IFluentCudOperation.DispatchEvent*` | Fire after the CUD call, **before** commit; success-only except `Func<bool,…>` | Raise on aggregate; runner/UoW dispatches post-commit (§2.6) | Obsolete Phase 3, removed 2.0 | Events now fire exactly once, after commit; cannot fire-then-rollback. |
| `IBaseCud.IsInTransaction` | Reflects service-held tx state | `context.Database.CurrentTransaction` in EF adapter; not on core abstractions | Obsolete Phase 3, removed 2.0 | No hidden state to reflect. |

### 3.2 Non-bool members

| Old member | New replacement | Status | Behavior difference |
|---|---|---|---|
| Callback `InsertAsync<TResult>(exist…)` / `UpdateAsync<TResult>(id…)` (all 4 + Phase 0 `EntityId` variants) | Plain code per §2.5 (query → `Result` → add/update → save) | Obsolete Phase 3, removed 2.0 | Exceptions already propagated in 1.10; no change until removal. |
| `object id` overloads (`DeleteAsync`, callback `UpdateAsync`) | `EntityId` overloads (shipped Phase 0) | Obsolete Phase 3, removed 2.0 | Typed at compile time. |
| `PipelineExtensions.BeforeSaveChanges` | UoW/runner post-commit dispatch (§2.6); `DispatchPendingEventsAsync` for retry/manual flows | Obsolete Phase 3, removed 2.0 | Dispatch after commit instead of before save; clear-after-success kept from Phase 0. |
| `DddConfig.AddDDDBaseServices()` | `AddDddEntityFramework<TContext>()` | Obsolete Phase 3, removed 2.0 | Also registers UoW/runner/repository/crud; idempotent. |
| `DddConfig.ConfigDDDEvents(assembly)` | `AddDddBase(o => o.ScanAssemblies(assembly))` | Obsolete Phase 3, removed 2.0 | Idempotent; assembly scan unchanged. |
| `EntityId.Value { get; set; }` | init-only (shipped in 1.10.0) | Removed-setter already | Documented breaking change in 1.10.0 CHANGELOG. |
| `BaseCud`/`FluentCud` (internal) | EF adapter implementations behind core interfaces | Internal; moved Phase 4 | No public surface. |
| Eight off-interface `BaseCud<…>` generic methods | — | Delete in Phase 5 (zero usages) | Reachable only via `InternalsVisibleTo`. |

---

## 4. Phased plan (every phase builds and passes tests alone)

- **Phase 1 — new abstractions beside the old API (1.x).**
  Add `Result`/`Error`, `IUnitOfWork`, `ITransactionRunner`,
  `TransactionOptions`, `IRepository<T>`, `ICrudService<TEntity>` interface,
  `IAuditable`/`ISoftDeletable`/`IHasConcurrencyToken`, `AddDddBase()` —
  all in the current single project, EF-free namespaces where possible
  (the assembly still references EF until Phase 4; tests prove the new
  types compile and behave with hand-written fakes). No changes to existing
  members. Unit tests for `Result`/domain fakes.
- **Phase 2 — EF adapter + interceptors (1.x).**
  EF implementations of §2.2–2.4 bound to `TContext`; post-commit dispatch in
  UoW/runner; cached typed dispatcher invoker (replacing `dynamic`, used by
  both old and new paths); `DddSaveChangesInterceptor` + options;
  `AddDddEntityFramework<TContext>()`; `BaseEntity : IAuditable`.
  Integration tests on SQLite per §5. Old `IBaseCud` implementation untouched
  except delegating dispatch to the new invoker.
- **Phase 3 — obsolete forwarders (1.x).**
  `[Obsolete(..., false)]` on every §3 member; classic/fluent forwarders
  re-implemented over the Phase 2 services where semantics allow (bool
  contract preserved exactly: catch → log → false, cancellation propagates,
  zero-row true). Tests proving forwarder behavior matches 1.10.0.
  Internal usages (tests) migrate to the new API except the forwarder tests.
- **Phase 4 — split projects + DX (1.x → 2.0 boundary).**
  Create `DDD.BaseModels.EntityFrameworkCore`; move EF types keeping
  namespaces (§1.2/1.3); core drops its EF reference (CI greps for
  `Microsoft.EntityFrameworkCore` under core sources = 0 hits); README
  quickstart rewrite, decision guide (mediator / service-layer / minimal
  API / worker examples), one small `samples/` app; AGENTS.md + skills
  updated for the new layout.
- **Phase 5 — low-priority smells (§4.1), separate commits.**
- **Phase 6 — release prep.**
  Remove `[Obsolete]` members (§3), bump to 2.0.0, package README verified
  in both nupkgs, SourceLink + symbols verified, CHANGELOG migration notes,
  full XML docs on every new public member (closes the CS1591 debt:
  remove `CS1591` from `WarningsNotAsErrors`).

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
- `Microsoft.EntityFrameworkCore.Relational` direct ref: grep-verified
  removal test; remove if unused.

---

## 5. Test plan

New tests per phase, mirroring existing folders (`Cud/`, `Domain/`,
`Events/`, `Query/`, `Dto/`, `Infrastructure/`), xUnit `[Fact]`, SQLite
in-memory, sequential execution, `SampleEventHandler.Reset()` discipline.

- **Domain unit:** `Result`/`Error` factories and kind mapping;
  `EntityId` init-only reflection lock (exists); `IAuditable` on
  `BaseEntity`; `ValueObject` empty-components hash (Phase 5).
- **EF integration (SQLite):** transaction commit persists all; rollback on
  exception and on failed `Result`; join existing transaction (inner work
  does not commit); empty transaction succeeds; cancellation propagates
  through runner/UoW/crud and rolls back; concurrency conflict →
  `ErrorKind.Conflict` via crud service; soft-delete conversion + query
  filter excludes deleted rows; audit stamping (Added vs Modified,
  `TimeProvider` fixed clock); **events only after successful commit**
  (failing handler post-commit: commit stands, exception surfaces, events
  retained, retry via `DispatchPendingEventsAsync` succeeds and dispatches
  exactly once more); execution-strategy path — SQLite has no retrying
  strategy by default, so assert the runner routes through
  `CreateExecutionStrategy()` with a counting wrapper strategy, and cover
  the retrying-provider behavior only if a testable provider is added.
- **Forwarder parity (Phase 3):** every §3.1 old API exercised against the
  Phase 0 regression suite (the 91 tests) with identical expectations,
  except where §3 documents a difference (e.g. missing-id delete).
- **Registration:** `AddDddBase`/`AddDddEntityFramework` idempotency
  (register twice → single descriptors), resolution end-to-end (extends the
  Phase 0 `ConfigTests` patterns).
- **Regression rule (unchanged):** red test first, then fix; widening runs
  build → area → full suite; new tests run twice (static-counter safety).

---

## 6. Open questions for the owner

1. **Consumers:** confirmed "own projects only"? Any external consumer
   changes the Phase 3→4→6 pacing (obsolete window length).
2. **Breaking-change policy:** confirm "breaking only in 2.0.0; 1.x keeps
   `[Obsolete]` forwarders" — including the interpreter's note that
   Phase 0's `EntityId.Value` init-only was already a documented 1.10.0
   source break per the explicit `EntityId` decision.
3. **EF Core version for net10.0:** multi-targeting `net8.0;net10.0` caps
   EF Core at the 9.x line (EF 10 targets net10 only). Options: stay on
   EF 8.0.19 (current, works via net8 asset on net10), move to latest EF 9.x
   patch (recommended if a bump is wanted), or drop net8.0 in 2.0 and use
   EF 10. Needs a decision before Phase 2 pins versions.
4. **Audit clock:** interceptor stamps use `TimeProvider` UTC — confirm no
   consumer depends on local-time `CreatedOn` today (library never stamps;
   consumers may stamp manually — interceptors would then double-stamp
   `UpdatedOn` only when enabled, so opt-in default-off covers this).
5. **`Guid` typed-key overloads:** Phase 0 added `EntityId` overloads.
   Add `Guid` overloads too (converting internally), or keep `EntityId`-only?
   Proposal assumes `EntityId`-only.
6. **Post-commit handler failure ownership:** §2.6 retains events and throws.
   Confirm callers (mediator handlers/service methods) are expected to catch
   and retry/log — vs. the library swallowing into a background retry
   (rejected here: no hidden infrastructure, per simplicity rule).
7. **Package split versioning:** lockstep versions for core + EF packages,
   or independent? Proposal assumes lockstep.
8. **Relational package:** any known consumer relying on the transitive
   `Microsoft.EntityFrameworkCore.Relational` reference? (Phase 5 removes
   it if unused.)

### Recommended cuts (for simplicity)

- Cut `DeletedOn`/deleted-by from `ISoftDeletable` — `IsDeleted` only;
  auditing beyond dates is consumer business.
- Cut a non-generic `ITransactionRunner.ExecuteAsync(Func<Task>)` throwing
  variant returning `Result` — keep only the two `Result`-returning forms
  plus work-throws semantics documented; fewer overloads to misuse.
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

*End of proposal. Stage 2 execution begins only on owner approval.*
