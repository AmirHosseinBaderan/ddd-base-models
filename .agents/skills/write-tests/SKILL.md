---
name: write-tests
description: Writes xUnit tests for this library following repo conventions — mirrored folders, DbHelper SQLite in-memory fixtures, FluentFixture, hand-rolled event recording, Method_Scenario_Result naming. Use when adding or extending tests in Src/Test.
---

# Write Tests

Test project: `DDD.BaseModels/Src/Test/Test.csproj` (xUnit 2.9.2, EF Core Sqlite
8.0.19, coverlet). There is **no mocking library** and no `[Theory]` usage yet —
hand-rolled fakes plus real EF Core/SQLite. Run everything from `DDD.BaseModels/`.

## 1. Pick the folder and level (placement mirrors the library area)

| Library area | Test folder | Level |
|---|---|---|
| `Service/Base/` (CUD) | `Src/Test/Cud/` (`BaseCudTests.cs`, `FluentCudTests.cs`) | EF integration via `DbHelper` |
| `Models/` | `Src/Test/Domain/DomainTests.cs` (holds `EntityIdTests`, `ValueObjectTests`, `AggregateRootTests`; namespace `Test.DomainModels`) | Pure unit |
| `Event/` | `Src/Test/Events/EventTests.cs` | Dispatcher + pipeline integration |
| `Service/Specification/`, `Pagination/`, `Base/QueryExtension` | `Src/Test/Query/QueryTests.cs` | Unit over `AsQueryable()`; EF only for `ToPaginationAsync`/evaluator |
| `Service/Dto/` | `Src/Test/Dto/DtoTest.cs` (class `DtoTest`, namespace `Test`) | Pure unit, reflection/`BuildType` |

Namespaces follow the folder: `Test.Cud`, `Test.Events`, `Test.Query`,
`Test.Infrastructure`, `Test.DomainModels` — don't copy `DtoTest.cs`'s plain `Test`.

## 2. Use the existing fixtures (in `Src/Test/Infrastructure/TestInfrastructure.cs`)

- `Sample : AggregateRootBase` — test aggregate, `Id` auto-set via `EntityId.CreateUniqueId()`,
  `Name`/`Value` props, `Raise(IDomainEvent)` exposes protected `AddEvent`.
- `SampleEvent : IDomainEvent` + `SampleEventHandler` — static `CallCount`/`LastEvent`,
  `Reset()` must be called first in every event test.
- `TestDbContext` — canonical mapping: `ValueConverter<EntityId, Guid>`, `HasKey(Id)`,
  `ValueGeneratedNever()`, `Ignore(Events)` (lines 59-73). Copy this for new contexts.
- `DbHelper.CreateDb()` → `TestDb` (`await using var db = …`); connection stays open
  for the test lifetime; `EnsureCreated()` gives real transactions on SQLite.
- `DbHelper.CreateDispatcherProvider()` → `ServiceProvider` with singleton
  `IDomainEventDispatcher` (`DomainEventDispatcher`) + scoped `SampleEventHandler`.
- `FluentFixture` (in `Cud/FluentCudTests.cs:12`) — wires `BaseCud` + dispatcher into a
  `FluentCud<TestDbContext, Sample>`; `IAsyncDisposable`. Reuse for fluent tests.

## 3. Patterns to copy

Classic CUD (`BaseCudTests.cs:12-25`):

```csharp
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
```

Fluent + events (`FluentCudTests.cs:39-51`): `SampleEventHandler.Reset()` first line,
`await using var fixture = new FluentFixture();`, assert `ok`, row count, **and** `CallCount`.

Query unit test (`QueryTests.cs:39-53`): build `.AsQueryable()` arrays, no DB;
reserve `DbHelper` for `ToPaginationAsync` / `SpecificationEvaluator` against EF.

## 4. Conventions

- `[Fact]` async `Task` methods; arrange/act/assert in one flow (comments optional,
  `DtoTest.cs` uses `// Act`/`// Assert`).
- Names: `Method_Scenario_Result` — `InsertAsync_Functional_ReturnsExistWhenAlreadyPresent`,
  `DeleteAsync_ByPredicate_RemovesMatching`, `WhereContains_IgnoresNullKeyword`,
  `Transaction_Rollback_DiscardsPendingChanges`.
- Plain `Assert.*` (`True`, `Equal`, `Single`, `NotNull`, `Contains`…). Assert observable
  state: return value, persisted rows (`CountAsync`/`FindAsync`/`SingleAsync`), handler
  counters, cleared `Events`, dictionary keys for DTOs. One behavior per test.
- Internals are directly constructible (`BaseCud`, `FluentCud`) via `InternalsVisibleTo "Test"`;
  logger is always `NullLogger<…>.Instance` — no test logging framework.
- Tests run **sequentially** (`AssemblyInfo.cs`: `DisableTestParallelization = true`)
  because of static counters — keep new shared-state tests reset-first.
- `DtoTest.cs` uses `Newtonsoft.Json` transitively (no direct reference in `Test.csproj`);
  prefer `System.Text.Json` or direct asserts in new tests.

## 5. Run

```bash
dotnet test Src/Test/Test.csproj --filter "FullyQualifiedName~Test.Cud"          # one area
dotnet test Src/Test/Test.csproj --filter "FullyQualifiedName~BaseCudTests.InsertAsync_Single"  # one test
dotnet test DDD.BaseModels.sln                                                  # full suite
```

## Checklist

- [ ] Correct mirrored folder + namespace; `[Fact]`, `Method_Scenario_Result` name
- [ ] Existing fixtures reused (`DbHelper`, `Sample`, `FluentFixture`); no new mocking lib
- [ ] `SampleEventHandler.Reset()` first in event tests
- [ ] Asserts cover return value **and** observable side effects (rows/events/keys)
- [ ] New tests pass twice; full suite still green
