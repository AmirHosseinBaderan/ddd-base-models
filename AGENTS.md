# AGENTS.md — DDD.BaseModels

## 1. Project overview

`DDD.BaseModels` is a small, opinionated Domain-Driven Design toolkit for .NET,
published as the NuGet package `DDD.BaseModels`. It gives consuming applications
base domain types (`BaseEntity`, `EntityId`, `ValueObject<T>`, `AggregateRootBase`),
domain-event dispatch, classic and fluent CUD services over EF Core, the Specification
pattern, pagination helpers, and a dynamic DTO builder. It is a **library only**:
no application, no HTTP layer, no `DbContext` of its own, nothing to run.

## 2. Tech stack

| Item | Value (from repo files) |
|---|---|
| Language / framework | C# (`net8.0`), `Nullable` + `ImplicitUsings` enabled in both projects |
| SDK pin | None — no `global.json`; any SDK supporting `net8.0` |
| Package version | `<Version>1.8.0</Version>` in library `.csproj` (`GeneratePackageOnBuild` = `True`) |
| Production dependency | `Microsoft.EntityFrameworkCore` `8.0.19` — the only direct package |
| Test stack | xUnit 2.9.2, `Microsoft.NET.Test.Sdk` 17.12.0, EF Core Sqlite 8.0.19 (in-memory), coverlet 6.0.2 |
| DI | `Microsoft.Extensions.DependencyInjection` abstractions (transitive via EF Core) |
| CI / Docker / lint | None — no CI workflow, Dockerfile, `.editorconfig`, or analyzer config |

## 3. Repository layout

Git root holds only `README.md`, `.gitignore`, this file, `.agents/`, and one nested
folder `DDD.BaseModels/` containing the solution. Do not "fix" the nesting unasked.

| Path | Layer | Responsibility |
|---|---|---|
| `DDD.BaseModels/DDD.BaseModels.sln` | — | Solution: library + test projects |
| `…/Src/DDD.BaseModels/Models/` | Domain | `BaseEntity`, `EntityId`, `ValueObject<T>`, `IAggregateRoot`, `AggregateRootBase`, `IDomainEvent`, `Result`/`Error`, optional contracts (`IAuditable`/`ISoftDeletable`/`IHasConcurrencyToken`) |
| `…/Src/DDD.BaseModels/Application/` | Application | `IUnitOfWork`, `ITransactionRunner`/`TransactionOptions`, `IRepository<T>`, `ICrudService<T>` (interfaces only until Phase 2) |
| `…/Src/DDD.BaseModels/Event/` | Events | `IDomainEventHandler<T>`, `IDomainEventDispatcher`, `DomainEventDispatcher`, `PipelineExtensions` |
| `…/Src/DDD.BaseModels/Service/Base/` | CUD + query | `IBaseCud`/`BaseCud`, `IFluentCud`/`FluentCud`/`FluentCudOperation`, `QueryExtension` |
| `…/Src/DDD.BaseModels/Service/Specification/` | Query | `ISpecification<T>`, `BaseSpecification<T>`, `SpecificationEvaluator` |
| `…/Src/DDD.BaseModels/Service/Pagination/` | Query | `PaginationResult<TResult>`, `PaginationExtension` |
| `…/Src/DDD.BaseModels/EntityFrameworkCore/` | EF adapter | `EfUnitOfWork`/`EfTransactionRunner`/`EfRepository`/`EfCrudService`, `DddSaveChangesInterceptor`, options, conventions, `AddDddInterceptors`/`AddDddEntityFramework` |
| `…/Src/DDD.BaseModels/Service/Dto/` | DTO | `DtoBuilder<T>`, `DtoFactory`, `DtoProfile<T>`, `DtoProfileRegistry`, `TypeBuilderExtensions` |
| `…/Src/DDD.BaseModels/Config.cs` / `Usings.cs` | Wiring | `DddConfig.AddDDDBaseServices()` / `ConfigDDDEvents(assembly)` / `AddDddBase(options)`; global usings (EF Core, `System.Linq.Expressions`) |
| `DDD.BaseModels/Src/Test/` | Tests | xUnit project mirroring library areas: `Cud/`, `Domain/`, `Dto/`, `Events/`, `Query/`, `Infrastructure/` |

Dependency rule: `Test` → `DDD.BaseModels` (one `ProjectReference`), never the reverse.
Library code must not depend on any consumer `DbContext` type — contexts enter only as
`TContext : DbContext`. Library grants internals via `<InternalsVisibleTo Include="Test" />`,
which tests rely on (`BaseCud`, `FluentCud` are `internal`).

## 4. Dependency management

- **No Central Package Management, no lock file.** No `Directory.Packages.props`, no
  `packages.lock.json`; every `PackageReference` carries `Version=` inline in its own
  `.csproj`. Do not invent a central version file.
- EF Core is pinned twice by hand: `Microsoft.EntityFrameworkCore` 8.0.19 (library) and
  `Microsoft.EntityFrameworkCore.Sqlite` 8.0.19 (tests). Bump both together, then
  restore/build/test. See the `manage-dependencies` skill.
- `Src/Test/Dto/DtoTest.cs` uses `Newtonsoft.Json`, **not** a direct reference — it
  arrives transitively via `Microsoft.NET.Test.Sdk`. Don't add new code depending on
  transitive-only packages without checking first.
- Shipping a public-API change means bumping `<Version>` in the library `.csproj`
  (builds produce the package). README still says v1.7.0; the project is 1.8.0.

## 5. Commands

Verified on this machine. Run from the solution folder `DDD.BaseModels/`:

```bash
dotnet restore DDD.BaseModels.sln
dotnet build DDD.BaseModels.sln
dotnet test DDD.BaseModels.sln
dotnet test Src/Test/Test.csproj --filter "FullyQualifiedName~Test.Cud"
dotnet test Src/Test/Test.csproj --filter "FullyQualifiedName~BaseCudTests.InsertAsync_Single"
```

- All tests: 156 passed per TFM (`net8.0` and `net10.0`) on clean `release/1.x`. Filter syntax is VSTest `FullyQualifiedName~<substring>`; add `-f net8.0` to test one TFM.
- **No run command** — class library; `dotnet run` will fail.
- `dotnet format DDD.BaseModels.sln --verify-no-changes` currently **fails** on
  unmodified `main` (pre-existing whitespace in `Service/Base/QueryExtension.cs` and
  `Src/Test/Dto/DtoTest.cs`). Don't run bare `dotnet format`: it rewrites unrelated files.
- NU1900 warnings (unreachable private NuGet source) are environmental user config,
  not code errors; builds/tests still succeed.

## 6. Architecture and conventions

- **Namespaces:** file-scoped. `Models/`, `Event/`, `Config.cs` → `DDD.BaseModels`;
  all of `Service/*` → `DDD.BaseModels.Service` (subfolders add no sub-namespace).
  Tests: `Test.Cud`, `Test.Events`, `Test.Query`, `Test.Infrastructure`,
  `Test.DomainModels` (folder `Domain/`), plain `Test` (`Dto/DtoTest.cs` — don't copy).
- **Shape of a feature:** public interface + `internal` implementation via primary
  constructors — `BaseCud<TContext,TEntity>(TContext, ILogger<…>)` (`BaseCud.cs:6`),
  `FluentCud(IBaseCud<,>, IDomainEventDispatcher)` (`FluentCud.cs:7`). Related small
  types are sometimes co-located (`IFluentCud`+`IFluentCudOperation` in `IFluentCud.cs`;
  `PaginationResult`+`PaginationExtension` in `Pagination.cs`) — match neighbours.
- **Classic CUD** (`IBaseCud`/`BaseCud`): saves immediately unless a transaction is
  active (`_autoSave`). Errors are **caught, `LogError(ex, "Exception in …")`, and
  returned as `false`** — never thrown. Functional overloads
  (`InsertAsync(existExpression, exist, create, final)`, `UpdateAsync(id, notFound,
  final, update)`) follow the same rule.
- **Fluent CUD** (`IFluentCud`/`FluentCud`): wraps `IBaseCud` (`AddAsync`→`InsertAsync`);
  each call returns awaitable `IFluentCudOperation`; `DispatchEvent*` runs after the CUD
  call. `DispatchEvent(...)`/`DispatchEventIf(...)` fire only on success;
  `DispatchEvent(Func<bool,…>)` always fires. Events dispatch **before** `CommitAsync`
  even inside a transaction.
- **Transactions:** `BeginTransactionAsync` (idempotent, `true` if already open) →
  deferred ops → `CommitAsync` (saves + commits, auto-rolls-back on failure) →
  `RollbackAsync`. State is private fields in `BaseCud`; services are scoped per request.
- **Aggregate events:** raise via protected `AddEvent(...)` in behavior methods on
  `AggregateRootBase`; dispatch on save via `PipelineExtensions.BeforeSaveChanges`
  (`Event/Pipeline.cs`) called from the consumer's `SaveChangesAsync` override.
  Handlers are `IDomainEventHandler<T>` found by assembly scan in `ConfigDDDEvents`.
- **Wiring (consumer):** `AddDDDBaseServices()` registers scoped `IBaseCud<,>` /
  `IFluentCud<,>`; `ConfigDDDEvents(typeof(Program).Assembly)` registers singleton
  `IDomainEventDispatcher` + scoped handlers. Consumer's `DbContext` must be registered too.
- **Naming:** `Async` suffix, `CancellationToken cancellationToken = default` last,
  `I`-prefixed interfaces, `TContext`/`TEntity`/`TResult`, `*Tests` classes,
  `Method_Scenario_Result` test names.
- **Logging/auth/validation:** logging only in `BaseCud`. No validation framework, no
  authorization, no HTTP/error-mapping layer here — consumers own those. Don't add them.
- **EF helpers:** `EntityId`↔`Guid` conversion is the consumer's job (§7);
  `SpecificationEvaluator.GetQuery`, `QueryExtension` (`WhereIf`, `OrderByIf`,
  `WhereContains`, `WhereIn`, `ToPagination*`) work on any `IQueryable<T>`.

## 7. Data access

- Library defines **no `DbContext`, no migrations, no connection strings** — no migration
  workflow here (no EF tools, no `Migrations/`). Consumers own context/provider/migrations.
- `TEntity : BaseEntity` (`Id : EntityId`, `CreatedOn`, `UpdatedOn`); aggregates also
  implement `IAggregateRoot` via `AggregateRootBase`.
- Canonical consumer mapping: `Src/Test/Infrastructure/TestInfrastructure.cs:59` —
  `ValueConverter<EntityId, Guid>`, `HasKey(s => s.Id)`, `ValueGeneratedNever()`,
  `builder.Ignore(s => s.Events)`. Copy it for any new test context.
- Tests: SQLite in-memory (`DataSource=:memory:`) via `DbHelper.CreateDb()`, keeping the
  `SqliteConnection` open for the test lifetime (`TestDb : IAsyncDisposable`), `EnsureCreated()`.

## 8. Testing

- xUnit `[Fact]` only (no `[Theory]` yet), plain `Assert.*`. **No mocking library** —
  hand-rolled recordings (static counters on `SampleEventHandler`) + real EF Core/SQLite.
- Placement mirrors the area: CUD→`Cud/`, domain→`Domain/` (one file `DomainTests.cs`
  holding `EntityIdTests`/`ValueObjectTests`/`AggregateRootTests`), events→`Events/`,
  query→`Query/`, DTO→`Dto/`. Shared fixtures in `Infrastructure/` (`Sample`,
  `SampleEvent`, `SampleEventHandler`, `TestDbContext`, `DbHelper`) and `FluentFixture`
  (in `Cud/FluentCudTests.cs`). See the `write-tests` skill.
- Level guide: pure logic (equality, pagination math, DTO building) → unit tests over
  in-memory `IQueryable`s; EF persistence/transactions/event dispatch → `DbHelper`
  integration tests (SQLite in-memory supports real transactions).
- Tests run **sequentially**: `Src/Test/AssemblyInfo.cs` sets
  `DisableTestParallelization = true` (static handler counters). Call
  `SampleEventHandler.Reset()` first in every event test.
- Internals testable directly: `new BaseCud<…>(context, NullLogger<…>.Instance)`.

## 9. Git conventions

Lowercase prefix: `create:` (new files/functionality), `update:` (changes incl.
fixes/refactors), `delete:` (removals) — e.g. `create: fluent base cud`. History also
contains `Update `/`Create ` variants; use the exact lowercase form now. Full workflow:
`.agents/skills/git-commit/SKILL.md`. Never push/amend/rebase unless explicitly asked.

## 10. Definition of done

- [ ] `dotnet build DDD.BaseModels.sln` clean, no **new** warnings (NU1900 noise aside)
- [ ] Tests in mirrored folder cover new behavior; full suite passes
- [ ] Classic/fluent CUD parity kept (see `add-cud-operation` skill)
- [ ] No layer violations; no secrets, local NuGet config, `.idea/` or `bin/`/`obj/` churn
- [ ] Public API change → `<Version>` bumped, README class reference updated
- [ ] Verified via the `verify-feature` skill before declaring done

## 11. Do and Don't

- **Do** follow `false`-on-error + `LogError` in `BaseCud` — don't throw from CUD
  operations or add result-object wrappers without being asked.
- **Do** keep classic/fluent parity: every `IBaseCud` op has a fluent counterpart
  (or documented reason it doesn't); transactions delegate.
- **Don't** make `BaseCud`/`FluentCud` public or widen APIs casually — `internal`
  behind public interfaces, exposed to tests only via `InternalsVisibleTo`.
- **Don't** dispose casually: `BaseCud.DisposeAsync` (`BaseCud.cs:27`) disposes the
  injected `DbContext`; `FluentCud` chains into it. Scoped DI owns disposal.
- **Don't** dispatch the same logical event via both `BeforeSaveChanges` and fluent
  `DispatchEvent` — that double-dispatches.
- **Don't** mutate `Id` after persistence or add events to `EntityId`/`ValueObject<T>`
  equality; treat ids as immutable despite the public setter on `EntityId.Value`.
- **Don't** commit `.idea/` or `bin/`/`obj/` (tracked in history by accident) — check
  `git status` before staging. Don't run bare `dotnet format` (§5).

## 12. Skills index

Skills live in `.agents/skills/<name>/SKILL.md`:

- `verify-feature` — finishing a feature/fix; asked to verify, check, or test a change.
- `git-commit` — asked to commit/save changes, or task finished and should be committed.
- `add-cud-operation` — adding/changing a create/update/delete operation.
- `add-domain-event` — adding a domain event, `IDomainEventHandler<T>`, or dispatch wiring.
- `write-tests` — writing/extending xUnit tests for a library area.
- `manage-dependencies` — adding/updating/removing a NuGet package or bumping version.

## Open questions

- Which README is canonical — repo-root or `DDD.BaseModels/README.md`? They differ
  (root uses `DispatchEvent(condition, true: …, false: …)` named args that don't match
  `IFluentCudOperation`'s parameter names).
- Is bare `dotnet format` expected to pass, or left to the IDE? It fails on `main`.
- Centralize EF versions (CPM) or is inline 8.0.19 per project intentional?
- Should `Newtonsoft.Json` in `DtoTest.cs` become a direct test reference?
