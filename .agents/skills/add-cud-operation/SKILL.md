---
name: add-cud-operation
description: Adds or changes a create/update/delete operation across IBaseCud/BaseCud and IFluentCud/FluentCud with classic/fluent parity. Use when adding a CUD method, changing insert/update/delete behavior, saving semantics, transactions, or functional insert/update overloads.
---

# Add CUD Operation

The library's main entry points are `IBaseCud<TContext,TEntity>` (`Service/Base/IBaseCud.cs`)
and `IFluentCud<TContext,TEntity>` (`Service/Base/IFluentCud.cs`). Every operation
exists in both flavors — classic and fluent parity is mandatory. Reference
implementation: `BaseCud` in `Service/Base/BaseCud.cs`, `FluentCud` +
`FluentCudOperation` in `Service/Base/FluentCud.cs`.

## 1. Decide the operation shape

- Single entity, `IEnumerable<TEntity>`, by id (`object`), by entity, or by
  `Expression<Func<TEntity,bool>>` predicate — mirror the existing overload sets exactly.
- Whether it is a plain `Task<bool>` operation or a functional overload in the
  style of `InsertAsync<TResult>(existExpression, exist, create, final)` /
  `UpdateAsync<TResult>(id, notFound, final, update)` in `IBaseCud.cs:29-39`.
- `Async` suffix; `CancellationToken cancellationToken = default` last.
- Constraints stay `where TEntity : BaseEntity where TContext : DbContext`.

## 2. Add it to the classic API first

1. Declare in `IBaseCud.cs` next to its Insert/Update/Delete siblings.
2. Implement in `BaseCud.cs`:
   - Public overload delegates to a private generic helper taking the `DbSet<TEntity1>`
     (pattern at `BaseCud.cs:162-261`); reuse the `SaveAsync` gate so transaction
     deferral (`_autoSave == false`) works automatically.
   - Wrap EF calls in the house error pattern — operations **never throw**:

     ```csharp
     try { /* EF call */ return await SaveAsync(cancellationToken); }
     catch (Exception ex) { logger.LogError(ex, "Exception in <Op>Async <item|list>"); return false; }
     ```

   - Keep the extra generic-entity overloads (`InsertAsync<TEntity1>` etc.) in mind:
     they exist on the concrete class but not the interface — do not add new public
     surface there without discussion.

## 3. Add the fluent counterpart

1. Declare in `IFluentCud.cs`. Naming map: `AddAsync` → classic `InsertAsync`;
   `UpdateAsync`/`DeleteAsync` keep their names. Return
   `IFluentCudOperation<TContext,TEntity>` — never `Task<bool>` directly.
2. Implement in `FluentCud.cs` as a one-liner wrapping the classic call:

   ```csharp
   public IFluentCudOperation<TContext, TEntity> AddAsync(TEntity entity, CancellationToken ct = default)
       => new FluentCudOperation<TContext, TEntity>(() => cud.InsertAsync(entity, ct), dispatcher, ct);
   ```

3. Dispatch semantics come free from `FluentCudOperation` — do not reimplement:
   `DispatchEvent(...)`/`DispatchEventIf(...)` fire only if the CUD returned `true`;
   `DispatchEvent(Func<bool, IDomainEvent>)` always fires with the real result.
   Remember dispatches run before `CommitAsync`, even inside a transaction.
4. Transactions delegate: `BeginTransactionAsync`/`CommitAsync`/`RollbackAsync` on
   `FluentCud` are one-line forwards to `IBaseCud`. If you change transaction
   behavior, change it in `BaseCud` only.

## 4. Wiring

No DI changes needed: `DddConfig.AddDDDBaseServices()` registers the open generics
`IBaseCud<,>` → `BaseCud<,>` and `IFluentCud<,>` → `FluentCud<,>` as scoped
(`Config.cs:9-15`). Both classes stay `internal` behind these interfaces.

## 5. Tests (see `write-tests` and `verify-feature` skills)

- Classic: `Src/Test/Cud/BaseCudTests.cs` — build via
  `DbHelper.CreateDb()` + `new BaseCud<TestDbContext, Sample>(db.Context, NullLogger<…>.Instance)`;
  assert the `bool` **and** persisted rows via `CountAsync`/`FindAsync`.
- Fluent: `Src/Test/Cud/FluentCudTests.cs` — use `FluentFixture`; call
  `SampleEventHandler.Reset()` first; assert `CallCount`/`LastEvent` per dispatch overload.
- Cover: single + list, by-id/predicate where applicable, transaction
  begin→op→commit persists and begin→op→rollback discards, failure returns `false`
  without dispatch for success-only overloads.

## 6. Docs and version

Public API changed → bump `<Version>` in `Src/DDD.BaseModels/DDD.BaseModels.csproj`
and update the class/method reference in `README.md` (root and/or nested — see
AGENTS.md open questions) and XML doc comments like those in `IFluentCud.cs`.

## Checklist

- [ ] `IBaseCud` + `BaseCud` and `IFluentCud` + `FluentCud` updated together (parity)
- [ ] Error pattern followed: caught, `LogError`, return `false` — never thrown
- [ ] `SaveAsync` gate reused so transactions defer correctly
- [ ] Tests for classic and fluent, incl. transaction commit/rollback and dispatch
- [ ] `<Version>` bumped; README/XML docs updated
- [ ] `dotnet build` + full `dotnet test DDD.BaseModels.sln` green (from `DDD.BaseModels/`)
