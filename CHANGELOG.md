# Changelog

All notable changes to `DDD.BaseModels` are documented here.
Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/);
versioning follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Phase 1 application abstractions (interfaces only; EF implementations land
  in Phase 2): `Result`/`Result<T>` and `Error`/`ErrorKind` in
  `DDD.BaseModels.Models` terms (`Result.cs`), `IUnitOfWork` (with
  `DispatchPendingEventsAsync`), `ITransactionRunner` + `TransactionOptions`,
  write-side `IRepository<TAggregate>`, and `ICrudService<TEntity>` under
  `DDD.BaseModels.Application`; optional contracts `IAuditable`,
  `ISoftDeletable`, `IHasConcurrencyToken`; and `DomainEventDispatchException`
  for post-commit handler failures (`Committed` always true, carries the
  undelivered events). All new public members carry full XML docs stating the
  transaction/event rules from the refactor proposal.
- `DddConfig.AddDddBase(options)` registration helper with
  `DddBaseOptions.ScanAssemblies(...)`, idempotent via `TryAdd`
  (singleton dispatcher + `TimeProvider`, scoped scanned handlers).
  Existing `AddDDDBaseServices`/`ConfigDDDEvents` are unchanged.
- EF implementations of the Phase 1 abstractions (single project for now;
  namespaces under `DDD.BaseModels.EntityFrameworkCore`): `EfUnitOfWork<TContext>`
  with a scoped, reference-keyed pending-event queue (snapshot before save,
  dispatch only after outermost commit or non-transactional save,
  `DomainEventDispatchException` on post-commit handler failure),
  `EfTransactionRunner<TContext>` (join mode, one execution-strategy unit,
  tracker+snapshot clearing on rollback/retry, dispatch strictly after the
  strategy returns), `EfRepository<TContext, TAggregate>`, and
  `EfCrudService<TContext, TEntity>` (only `DbUpdateConcurrencyException`
  maps to `Error.Conflict`). Registration via
  `AddDddEntityFramework<TContext>(options)` (idempotent; open-generic
  repository/crud services via arity-1 adapters) plus
  `DbContextOptionsBuilder.AddDddInterceptors(IServiceProvider)` for the
  consumer's own `AddDbContext` call.
- Opt-in save pipeline: `DddEntityFrameworkOptions` (auditing, soft delete,
  concurrency token; all default off), `DddSaveChangesInterceptor`
  (UTC audit stamps via `TimeProvider`, soft-delete conversion, token
  rotation), `ConfigureDddConventions` (EntityId↔Guid converter, Events
  ignored, concurrency-token marking), and `ApplyDddSoftDeleteFilters`.
  `BaseEntity` now implements `IAuditable` (additive).
- `DomainEventDispatcher` no longer uses `dynamic`: handlers are invoked
  through a cached typed invoker, so non-public handler types dispatch
  correctly (previously `RuntimeBinderException`). Sequential order and
  exception propagation are unchanged.
- EF Core central versions are now per target framework: `net8.0` stays on
  EF Core 8.0.19, `net10.0` uses EF Core 10.0.16. The test project
  multi-targets `net8.0;net10.0`, so `dotnet test` runs the suite on both.

### Deprecated

- Phase 3 obsolete attributes (warnings only in 1.x; removal in 2.0). Every message names its
  replacement and points at README §12 "Migrating from IBaseCud". No implementation changed.
  - `DDDOBS001` — `IBaseCud<,>`, `IFluentCud<,>`, `IFluentCudOperation<,>`, `CudTransactionOptions`:
    use `IUnitOfWork` / `ITransactionRunner` / `IRepository<T>` / `ICrudService<T>` and raise events
    on the aggregate.
  - `DDDOBS002` — `PipelineExtensions`: use `IUnitOfWork.SaveChangesAsync` post-commit dispatch.
  - `DDDOBS003` — `DddConfig.AddDDDBaseServices` → `AddDddEntityFramework<TContext>()`;
    `DddConfig.ConfigDDDEvents` → `AddDddBase(o => o.ScanAssemblies(...))`.
  An `[Obsolete]` reflection test locks this list and the stays-in-2.0 list (domain,
  specification, pagination, DTO, query extensions, new abstractions carry no attribute).

### Changed

- Correction: 1.10.0 was never published (not on nuget.org), so the
  `EntityId.Value` init-only change in its notes below is reverted on the
  1.x line — `Value` is a normal setter again here. Init-only is deferred
  to the 2.0 line only.

## [1.10.0] - 2026-12-14

### Added

- Build infrastructure: `Directory.Build.props` (Nullable, ImplicitUsings,
  deterministic build, library-only warnings-as-errors, XML doc generation,
  minimal .NET analyzers), Central Package Management
  (`Directory.Packages.props`), repo `nuget.config` pinned to nuget.org,
  `global.json` SDK pin (10.0.404), `.editorconfig`, and a GitHub Actions
  CI workflow (restore/build/test).
- Library now multi-targets `net8.0` and `net10.0` (test project stays
  `net8.0`).
- SourceLink (`Microsoft.SourceLink.GitHub`, build-time only) so published
  packages carry repository source mapping.

### Added

- Typed-key overloads so callers no longer need `object id`:
  `IBaseCud.DeleteAsync(EntityId, …)`,
  `IBaseCud.UpdateAsync<TResult>(EntityId, …)` (both final variants), and
  `IFluentCud.DeleteAsync(EntityId, …)`. Existing `object` overloads are
  unchanged.
- Optional `CancellationToken` parameters at the end of the four
  callback-style overloads (`InsertAsync<TResult>` x2, `UpdateAsync<TResult>`
  x2 on `IBaseCud`). Source-compatible; the token is forwarded to the
  existence/lookup query and to the inner insert/update.

### Changed

- `PipelineExtensions.BeforeSaveChanges` now clears aggregate events only
  after a successful dispatch. If a handler throws, the exception
  propagates and the events stay on the aggregate for retry (previously
  they were cleared first and lost). The double-dispatch risk between
  fluent `DispatchEvent*` and this pipeline is now documented in both the
  XML docs and the README; the full single-mechanism fix is designed in
  `docs/refactor-proposal.md`.
- **BREAKING (source/binary): `EntityId.Value` is now init-only**
  (`{ get; init; }` instead of `{ get; set; }`). Mutating a persisted id's
  `Value` after creation no longer compiles. Construct ids with
  `EntityId.Create(Guid)`, `EntityId.CreateUniqueId()`, the implicit
  `Guid → EntityId` conversion, or an object initializer
  (`new EntityId { Value = … }`), all of which keep working. Implicit/explicit
  `Guid` conversions are unchanged.
- `CommitAsync` failure handling no longer masks the original error:
  rollback now runs with `CancellationToken.None` through the protected
  `TryRollbackAsync` helper in both the cancellation and failure paths,
  and `RollbackAsync` always disposes the transaction and clears state
  (even when the rollback itself throws).
- `BaseCud.DisposeAsync` (and therefore `FluentCud.DisposeAsync`, which
  chains into it) no longer disposes the injected `DbContext`. A service
  must never dispose a context it did not create; the DI scope owns the
  context. Only the service's own transaction is disposed.
- Cancellation is no longer swallowed by bool CUD operations: every
  `catch (Exception)` path in `BaseCud` (insert/update/delete/save/commit)
  rethrows `OperationCanceledException`. Previously a cancelled call was
  logged and reported as `false`, indistinguishable from a database
  failure. `SaveAsync` also checks the token explicitly, because EF Core
  skips the check when nothing is pending.
- `SaveAsync` and `CommitAsync` now return `true` when the save succeeds
  with zero rows written (previously `false` via a `> 0` comparison). An
  empty transaction commits and returns `true`, and
  `ExecuteInTransactionAsync<TResult>` no longer throws
  `InvalidOperationException` for it. Success now means "no exception".
  Deleting a non-existent id therefore also returns `true`.
- The two READMEs (repo root and `DDD.BaseModels/`) are merged into the
  repo-root `README.md`; the nested copy is removed and its correct
  `DispatchEvent(condition, whenTrue, whenFalse)` example is kept.

### Notes

- `CS1591` (missing XML documentation) warnings are expected during the
  Phase 0 safety net: doc generation is on, but the full XML doc pass on
  the existing public API lands with the Stage 2 refactor. They are
  warnings, not errors, via `WarningsNotAsErrors` in
  `Directory.Build.props` — they are not suppressed.
- `NU1902` for the build-time-only `Microsoft.Build.Tasks.Git` SourceLink
  task is likewise a warning, not an error; revisit when a patched task
  ships.
