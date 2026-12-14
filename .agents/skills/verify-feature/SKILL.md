---
name: verify-feature
description: Validates a finished feature, fix, or change end-to-end by writing tests for it and running build plus the full suite. Use whenever an agent finishes implementing something, or the user asks to verify, check, or test a change.
---

# Verify Feature

Purpose: prove a change works instead of assuming it. This is a library
(`DDD.BaseModels`, net8.0): "end-to-end" means public interface → internal
implementation → EF/SQLite persistence → event dispatch, as applicable.

All commands run from `DDD.BaseModels/` (the folder containing the `.sln`).

## 1. Scope the change

```bash
git status
git diff <base-branch> --stat   # and the full diff for touched files
```

List the layers, entry points, interfaces, implementations, and configs touched.
State in one short paragraph what behavior must now be true. Remember the
dependency rule: `Test` → `DDD.BaseModels` only; the library must not gain a
reference to tests or to a consumer `DbContext` type.

## 2. Derive scenarios before writing tests

- Happy path for each new/changed public method (single and list overloads where both exist).
- Not-found / conflict paths: functional `InsertAsync(existExpression, exist, …)` already-present,
  functional `UpdateAsync(id, notFound, …)` missing id, delete of a non-existent id.
- Failure path: persistence failure returns `false` from classic CUD (never throws);
  fluent dispatch still follows the success/failure rules of each overload.
- Side effects: rows actually persisted (assert via `DbContext` queries, not just the `bool`),
  events dispatched exactly once (`SampleEventHandler.CallCount`), aggregate `Events` cleared.
- Transactions: commit persists all; rollback discards all; second `BeginTransactionAsync` is a no-op.
- Edge/boundary: empty collections, null/empty keywords (`WhereContains`), page 0 / `pageSize` 0
  pagination, zero equality components.
- Regression: behavior of untouched overloads and the fluent/classic parity for the same operation.

## 3. Choose test levels (this repo's conventions)

- Pure logic — `EntityId`, `ValueObject<T>`, `PaginationExtension`, `QueryExtension`
  over in-memory `IQueryable`, `DtoBuilder` dictionary building: plain xUnit unit tests,
  no EF needed (see `Src/Test/Query/QueryTests.cs`, `Src/Test/Domain/DomainTests.cs`).
- Persistence, transactions, specifications against EF, event dispatch: integration
  tests through `DbHelper.CreateDb()` (SQLite in-memory, `EnsureCreated()`) and, for
  fluent dispatch, `FluentFixture` in `Src/Test/Cud/FluentCudTests.cs`.
- Prefer the lowest level that proves the behavior, but cover interface → impl →
  database at least once when a public CUD/event API changed.

## 4. Write the tests

Follow `write-tests` skill plus these rules:

- xUnit `[Fact]`, plain `Assert.*`, one behavior per test, `Method_Scenario_Result` names
  (e.g. `InsertAsync_Single_PersistsEntity`, `Transaction_Rollback_DiscardsPendingChanges`).
- Place in the mirrored folder: CUD → `Src/Test/Cud/`, events → `Src/Test/Events/`,
  query → `Src/Test/Query/`, domain → `Src/Test/Domain/`, DTO → `Src/Test/Dto/`.
- Reuse `DbHelper.CreateDb()`, `Sample`, `SampleEvent`, `SampleEventHandler`, `FluentFixture`;
  construct internals directly with `NullLogger<IBaseCud<TestDbContext, Sample>>.Instance`.
- Event tests: `SampleEventHandler.Reset()` first (tests run sequentially,
  `DisableTestParallelization = true` in `Src/Test/AssemblyInfo.cs`).
- Assert observable outcomes: returned `bool`/result, row counts via `CountAsync`/`FindAsync`,
  `CallCount`/`LastEvent`, cleared `Events`. No assertion-free or always-passing tests,
  no `Thread.Sleep` / timing waits.

## 5. Run in widening circles

```bash
dotnet build DDD.BaseModels.sln
dotnet test Src/Test/Test.csproj --filter "FullyQualifiedName~<NewTestClassOrName>"
dotnet test Src/Test/Test.csproj --filter "FullyQualifiedName~Test.Cud"   # affected area
dotnet test DDD.BaseModels.sln                                            # full suite (45 tests on main)
```

Note: `dotnet format --verify-no-changes` fails on pre-existing whitespace in
`Service/Base/QueryExtension.cs` and `Src/Test/Dto/DtoTest.cs` — do not chase that
unless the task is formatting; do not run bare `dotnet format`.

## 6. Handle failures honestly

Classify each failure: product bug, test bug, or pre-existing. Fix product bugs in
product code, test bugs in the test. Never weaken/skip/delete a test or loosen an
assertion to get green. Confirm pre-existing failures by checking the same tests on
the base branch (`git stash` is for the human's work — report, don't stash, unless asked).

## 7. Check flakiness

Run the new tests at least twice; run the transaction/event tests again if the change
touches concurrency, static state (`SampleEventHandler`, `DtoProfileRegistry`), or DB state.

## 8. Check the rules

- No new project references violating `Test` → library direction; no consumer `DbContext`
  type hardcoded in library code (generic `TContext : DbContext` only).
- Classic/fluent parity kept; no public exposure of `BaseCud`/`FluentCud`.
- No secrets, local NuGet config, `.idea/`, or `bin/`/`obj/` churn in `git status`.

## 9. Report

What changed; scenarios covered (passed/failed each); tests added (file paths);
commands run and results; failures found and how resolved; remaining risks/gaps.

## Checklist

- [ ] Scope paragraph written from `git diff`
- [ ] Happy, not-found/conflict, failure, side-effect, and regression scenarios listed
- [ ] Tests placed in mirrored folder, naming and fixtures per repo convention
- [ ] Build clean; new tests pass twice; affected area and full suite pass
- [ ] Failures classified honestly; nothing skipped or weakened
- [ ] No layer violations or leaked local files
- [ ] Report delivered in the format above
