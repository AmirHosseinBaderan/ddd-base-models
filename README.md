# DDD.BaseModels

A small, opinionated Domain-Driven Design toolkit for .NET 8 built on top of Entity Framework Core.
It provides base model types, a domain-event dispatcher, a classic and a **fluent** CUD (Create/Update/Delete)
service, the Specification pattern, pagination helpers, and a dynamic DTO builder.

> Package: `DDD.BaseModels` (v1.10.0) · Target frameworks: `net8.0`, `net10.0` · Depends on `Microsoft.EntityFrameworkCore` 8.0.19 and `Microsoft.EntityFrameworkCore.Relational` 8.0.19.

---

## Table of Contents
1. [Getting Started (Dependency Injection)](#1-getting-started-dependency-injection)
2. [Application Abstractions (recommended)](#2-application-abstractions-recommended)
3. [Domain Model](#3-domain-model)
4. [Domain Events](#4-domain-events)
5. [Classic CUD — `IBaseCud` / `BaseCud`](#5-classic-cud--ibasecud--basecud)
6. [Fluent CUD — `IFluentCud` / `FluentCud`](#6-fluent-cud--ifluentcud--fluentcud)
7. [Transactional Operations](#7-transactional-operations)
8. [Querying — Specifications & Extensions](#8-querying--specifications--extensions)
9. [Pagination](#9-pagination)
10. [Dynamic DTO Builder](#10-dynamic-dto-builder)
11. [Class Reference](#11-class-reference)
12. [Migrating from IBaseCud](#12-migrating-from-ibasecud)

---

## 1. Getting Started (Dependency Injection)

Register the services and domain-event infrastructure once at startup:

```csharp
using DDD.BaseModels;

// In Program.cs / Startup.cs
builder.Services.AddDDDBaseServices();          // registers IBaseCud<,> and IFluentCud<,>
builder.Services.ConfigDDDEvents(typeof(Program).Assembly); // registers the dispatcher + handlers
```

- `AddDDDBaseServices()` registers `IBaseCud<TContext,TEntity>` → `BaseCud<,>` and
  `IFluentCud<TContext,TEntity>` → `FluentCud<,>` as **scoped** services.
- `ConfigDDDEvents(assembly)` registers `IDomainEventDispatcher` (singleton) and scans the given
  assembly for all `IDomainEventHandler<T>` implementations.

Both `IBaseCud` and `IFluentCud` are resolved from the DI container and require your `DbContext`
to also be registered.

---

## 2. Application Abstractions (recommended)

For new code prefer the transaction-runner/unit-of-work abstractions over the classic and fluent
CUD services (§5–§6 remain fully supported in 1.x). They work the same from CQRS handlers, plain
service classes, minimal APIs, and background workers — no mediator is required.

```csharp
// Program.cs — core registration (idempotent)
builder.Services.AddDddBase(options =>
{
    options.ScanAssemblies(typeof(Program).Assembly);   // IDomainEventHandler<T> discovery
});

// Line 1: your DbContext with DDD interceptors attached (options are DI-resolved,
// so register DddEntityFrameworkOptions via AddDddEntityFramework before first use)
builder.Services.AddDbContext<AppDbContext>((sp, o) => o.UseNpgsql(...).AddDddInterceptors(sp));

// Line 2: EF adapter services bound to your context (services only — no interceptor wiring)
builder.Services.AddDddEntityFramework<AppDbContext>(options =>
{
    options.EnableAuditing = true;      // stamp CreatedOn/UpdatedOn (UTC)
    options.EnableSoftDelete = true;    // Delete -> IsDeleted + query filter
});
```

```csharp
// Your DbContext — one conventions line (EntityId<->Guid converter, Events ignored,
// IHasConcurrencyToken marked as concurrency token):
protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    => configurationBuilder.ConfigureDddConventions();

// OnModelCreating: modelBuilder.ApplyDddSoftDeleteFilters();  // when soft delete is on
```

```csharp
// Handler/service style — create the aggregate INSIDE the delegate:
public async Task<Result<Guid>> Handle(CreateOrder command, CancellationToken ct)
{
    return await runner.ExecuteAsync(token =>
    {
        var order = new Order(command.CustomerId);   // raises OrderCreatedEvent internally
        repository.Add(order);
        return Task.FromResult(Result.Success(order.Id.Value));
    }, cancellationToken: ct);
    // runner saves + commits -> events dispatched -> handlers run in a fresh scope
}
```

Rules worth knowing:

- **Handlers run in a fresh DI scope** with their own DbContext and transaction — never reuse the
  committing scope's context inside a handler.
- **Load aggregates inside the runner delegate.** On execution-strategy retry the ChangeTracker is
  cleared and the delegate re-runs; entities captured from outside would be detached and lost.
- **Retry may re-run your delegate** (begin + work + save + commit run as one strategy unit), so the
  work must be repeatable.
- Events dispatch **only after the outermost commit** (or a successful non-transactional save).
  A handler failure after commit throws `DomainEventDispatchException` (`Committed == true`):
  the data is already written — do not blindly retry the whole operation; drain the retained
  queue with `IUnitOfWork.DispatchPendingEventsAsync()` instead.
- `ICrudService<T>` is the simple-CRUD convenience (`AddAndSaveAsync`, `UpdateAndSaveAsync` for
  tracked instances, `UpdateDetachedAndSaveAsync` for full-row detached updates,
  `DeleteAndSaveAsync`); rich aggregates use `IRepository<T>` + `IUnitOfWork`, or
  `ITransactionRunner` when a transaction boundary is needed.
- Custom `TimeProvider`: register it **before** `AddDddBase()` (which try-adds the system clock).
- Calling `DbContext.SaveChangesAsync` directly bypasses `EfUnitOfWork`: pending events are not
  dispatched until a later save through the unit of work.
- Events raised by handlers during dispatch are enqueued for the next pass (own-context aggregates
  only — handlers have their own DbContext in their fresh scope), never dispatched in the same pass.
- Mixing legacy `IBaseCud` (§5) and the unit of work in one scope is allowed but discouraged: two
  event-timing mechanisms over one shared change tracker.

## 3. Domain Model

| Class | What it does | How to use |
|-------|--------------|------------|
| `BaseEntity` | Root of every persisted entity. Holds `EntityId Id`, `DateTime CreatedOn`, and `DateTime? UpdatedOn`. | Inherit your entities from it. |
| `EntityId` | Strongly-typed GUID identifier (`ValueObject<EntityId>`). Supports `==`/`!=` against `EntityId` and `Guid`, plus implicit `Guid → EntityId` and explicit `EntityId → Guid` casts. | `EntityId.CreateUniqueId()`, `EntityId.Create(guid)`, or just pass a `Guid` (implicit cast). |
| `ValueObject<T>` | Base class for value objects with structural equality (compares `GetEqualityComponents()`). | Inherit and implement `GetEqualityComponents()`. |
| `IAggregateRoot` | Marker + contract for aggregates: exposes `ICollection<IDomainEvent> Events` and `ClearEvents()`. | Implemented by `AggregateRootBase`. |
| `AggregateRootBase` | `BaseEntity` that is also an `IAggregateRoot`. Collects domain events via `AddEvent(...)` and exposes `Events` / `ClearEvents()`. | Inherit your aggregates from it; call `AddEvent(new MyEvent())` inside behavior methods. |
| `IDomainEvent` | Contract for a domain event. Carries `DateTime CreatedOn`. | Implement for each event type. |

```csharp
public class Order : AggregateRootBase
{
    public EntityId CustomerId { get; set; }

    public void Ship()
    {
        // ... business logic ...
        AddEvent(new OrderShippedEvent(Id)); // collected, dispatched on save
    }
}
```

---

## 4. Domain Events

| Class | What it does | How to use |
|-------|--------------|------------|
| `IDomainEventDispatcher` | Dispatches a collection of `IDomainEvent`s to their handlers. | Injected automatically; you normally don't call it directly. |
| `DomainEventDispatcher` | Default dispatcher. Resolves `IDomainEventHandler<T>` for each event from a **scoped** service provider and invokes `HandleAsync`. | Registered by `ConfigDDDEvents`. |
| `IDomainEventHandler<T>` | Handles a single event type. | Implement `HandleAsync(T domainEvent, CancellationToken ct)`. |
| `PipelineExtensions.BeforeSaveChanges` | Extension on `DbContext` that pulls pending events from `AggregateRootBase` entities in the change tracker, dispatches them in one batch, and clears them only after a successful dispatch (a throwing handler propagates and the events are retained for retry). | Call inside your `SaveChangesAsync` override (or before commit). |

**Event handler example**
```csharp
public class OrderShippedHandler : IDomainEventHandler<OrderShippedEvent>
{
    public Task HandleAsync(OrderShippedEvent domainEvent, CancellationToken ct = default)
    {
        // send email, publish to bus, etc.
        return Task.CompletedTask;
    }
}
```

> Tip: wire `PipelineExtensions.BeforeSaveChanges(dbContext, dispatcher, ct)` into your `DbContext.SaveChangesAsync`
> so aggregate events are dispatched automatically whenever EF persists changes.
>
> Warning — double dispatch: fluent `DispatchEvent*` (§6) fires immediately after each operation, before
> commit. Dispatching the same logical event through both the fluent API and `BeforeSaveChanges` sends it
> twice. Choose exactly one dispatch path per logical event.

---

## 5. Classic CUD — `IBaseCud` / `BaseCud`

`IBaseCud<TContext, TEntity>` is the non-fluent CUD contract; `BaseCud<,>` is its implementation.
Every mutating method **saves immediately** (unless a transaction is active — see §7).

**Methods**
- `Task<bool> InsertAsync(TEntity entity)` / `InsertAsync(IEnumerable<TEntity> entities)`
- `Task<bool> UpdateAsync(TEntity entity)` / `UpdateAsync(IEnumerable<TEntity> entities)`
- `Task<bool> DeleteAsync(object id)` / `DeleteAsync(TEntity entity)` / `DeleteAsync(IEnumerable<TEntity> entities)` / `DeleteAsync(Expression<Func<TEntity,bool>> where)`
- `Task<bool> SaveAsync(CancellationToken)` — flushes pending changes (no-op when a transaction is active).
- `bool IsInTransaction` — `true` while a transaction started by this service is active.
- `Task<bool> BeginTransactionAsync(CancellationToken)` — starts a transaction (defers saves).
- `Task<bool> BeginTransactionAsync(CudTransactionOptions? options, CancellationToken)` — starts a transaction with options (e.g. isolation level); joins the active transaction if one is already open.
- `Task<bool> CommitAsync(CancellationToken)` — saves and commits the transaction.
- `Task RollbackAsync(CancellationToken)` — rolls back the transaction and detaches tracked changes so they cannot be flushed by a later save.
- Transactional (scoped) helpers — run work inside a transaction (see §7):
  - `Task<bool> ExecuteInTransactionAsync(Func<Task<bool>> work, CudTransactionOptions? options = null, CancellationToken)` — commits when `work` returns `true`, rolls back when it returns `false` or throws (rethrown).
  - `Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> work, CudTransactionOptions? options = null, CancellationToken)` — commits and returns the result; rolls back and rethrows on failure.
- Functional helpers:
  - `Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity,bool>> existExpression, Func<TResult> exist, Func<TEntity> create, Func<TEntity?,TResult> final)`
  - `Task<TResult> InsertAsync<TResult>(Expression<Func<TEntity,bool>> existExpression, Func<TResult> exist, Func<TEntity> create, Func<TEntity?,Task<TResult>> final)`
  - `Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound, Func<TEntity?,Task<TResult>> final, Func<TEntity,TEntity> update)`
  - `Task<TResult> UpdateAsync<TResult>(object id, Func<TResult> notFound, Func<TEntity?,TResult> final, Func<TEntity,TEntity> update)`

**Usage**
```csharp
await cud.InsertAsync(order);
await cud.UpdateAsync(order);
await cud.DeleteAsync(orderId);

// "insert only if it doesn't already exist"
await cud.InsertAsync(
    existExpression: x => x.Code == code,
    exist: () => Results.Conflict(),
    create: () => new Order { Code = code },
    final: created => Results.Ok(created?.Id));
```

---

## 6. Fluent CUD — `IFluentCud` / `FluentCud`

`IFluentCud<TContext, TEntity>` is a **fluent** wrapper around `IBaseCud` that merges CUD operations
with **domain-event dispatching**. Each mutating call returns an `IFluentCudOperation` which is
**awaitable** (returns the CUD success `bool`) and can be chained with `DispatchEvent(...)` calls
that run *after* the CUD operation completes.

**Fluent operations** (all return `IFluentCudOperation<TContext,TEntity>`)
- `AddAsync(TEntity)` / `AddAsync(IEnumerable<TEntity>)`
- `UpdateAsync(TEntity)` / `UpdateAsync(IEnumerable<TEntity>)`
- `DeleteAsync(object id)` / `DeleteAsync(TEntity)` / `DeleteAsync(IEnumerable<TEntity>)` / `DeleteAsync(Expression<Func<TEntity,bool>> where)`

**`IFluentCudOperation` — `DispatchEvent` overloads**
- `DispatchEvent(bool condition, Func<IDomainEvent> whenTrue, Func<IDomainEvent> whenFalse)` — picks an event by condition (only when the CUD succeeded).
- `DispatchEventIf(bool condition, Func<IDomainEvent> event)` — dispatches only if the condition *and* the CUD succeeded.
- `DispatchEvent(Func<IDomainEvent> event)` — dispatches when the CUD succeeded.
- `DispatchEvent(Func<bool, IDomainEvent> onResult)` — picks an event from the actual CUD result (success/failure).
- `Task<bool> ExecuteAsync()` — runs the CUD + queued dispatches and returns the CUD success.

The operation is awaitable, so you can `await` it directly; chaining multiple `DispatchEvent` calls is supported.

**Usage**
```csharp
// Condition-based dispatch (true/false events)
await _cud.AddAsync(entity)
    .DispatchEvent(condition, () => new TrueEvent(), () => new FalseEvent());

// Only dispatch when the insert actually succeeded
await _cud.AddAsync(order)
    .DispatchEvent(() => new OrderCreatedEvent(order.Id));

// Conditional dispatch
await _cud.UpdateAsync(order)
    .DispatchEventIf(order.IsPaid, () => new OrderPaidEvent(order.Id));

// Choose event based on the real result
await _cud.DeleteAsync(id)
    .DispatchEvent(success => success ? new OrderDeletedEvent(id) : new DeleteFailedEvent(id));

// Chain multiple events
await _cud.AddAsync(order)
    .DispatchEvent(() => new OrderCreatedEvent(order.Id))
    .DispatchEventIf(order.IsPaid, () => new OrderPaidEvent(order.Id));
```

> Note: fluent `DispatchEvent` callbacks fire right after each operation (before any explicit
> `CommitAsync`). If you need events to dispatch only after a successful commit, combine the
> fluent API with a transaction (§7) and dispatch in the `onResult` overload.

---

## 7. Transactional Operations

Both `IBaseCud` and `IFluentCud` support explicit transactions **without any external state object**.
Internally they open an EF Core `IDbContextTransaction` and flip an `_autoSave` flag so that
individual operations are **deferred** until you commit.

**Manual flow**
1. `BeginTransactionAsync()` — opens a transaction and stops auto-saving after each operation.
2. Perform any number of `InsertAsync` / `UpdateAsync` / `DeleteAsync` (or fluent `AddAsync`/etc.).
3. `CommitAsync()` — saves everything in one `SaveChangesAsync` and commits the transaction.
   On failure it automatically rolls back.
4. `RollbackAsync()` — discards pending changes, detaches tracked entities, and ends the transaction.

```csharp
// Classic
await cud.BeginTransactionAsync();
await cud.InsertAsync(order);
await cud.InsertAsync(orderItem);
await cud.CommitAsync();   // one transaction; auto-rollback on failure

// Fluent
await _cud.BeginTransactionAsync();
await _cud.AddAsync(order).DispatchEvent(() => new OrderCreatedEvent(order.Id));
await _cud.AddAsync(orderItem);
await _cud.CommitAsync();
```

When no transaction is active, every operation saves immediately — existing behavior is unchanged.
`IsInTransaction` tells you whether a transaction started by the service is currently active.

### Transaction options (`CudTransactionOptions`)

`BeginTransactionAsync` also accepts a `CudTransactionOptions` with an optional
`IsolationLevel` (`null` = provider default). An unsupported level for your provider surfaces
the provider's exception (e.g. SQLite rejects `Chaos` and `Snapshot`).

```csharp
using System.Data;

await cud.BeginTransactionAsync(new CudTransactionOptions { IsolationLevel = IsolationLevel.Serializable });
await cud.InsertAsync(order);
await cud.CommitAsync();
```

### Scoped transactions (`ExecuteInTransactionAsync`)

`ExecuteInTransactionAsync` wraps the manual flow: it begins a transaction, runs your work with
saves deferred, then commits — or rolls back when the work returns `false` or throws (the
exception is rethrown). Because classic CUD operations return `false` instead of throwing on
error, the `Func<Task<bool>>` overload is the natural fit: return `false` to roll everything back.

```csharp
// Bool overload: false (or a throw) rolls back
var ok = await cud.ExecuteInTransactionAsync(async () =>
{
    var orderOk = await cud.InsertAsync(order);
    var itemOk = await cud.InsertAsync(orderItem);
    return orderOk && itemOk;
});

// Generic overload: commits and returns the result; throws roll back
var orderId = await cud.ExecuteInTransactionAsync(async () =>
{
    await cud.InsertAsync(order);
    await cud.InsertAsync(orderItem);
    return order.Id;
});
```

Nesting joins the ambient transaction instead of starting a new one: an inner
`ExecuteInTransactionAsync` (or a second `BeginTransactionAsync`) is a no-op, and only the
outermost call commits or rolls back. So an inner `false` only rolls back when the outer work
also returns `false` (or throws).

`IFluentCud` mirrors all of the above (`ExecuteInTransactionAsync`, `BeginTransactionAsync(options)`,
`IsInTransaction`). Note that fluent `DispatchEvent` callbacks still fire as each operation runs —
before the commit — so if a later operation fails and the transaction rolls back, already-dispatched
events are not recalled.

---

## 8. Querying — Specifications & Extensions

| Class | What it does | How to use |
|-------|--------------|------------|
| `ISpecification<T>` | Contract describing a query: `Criteria`, `Includes`, `IncludeStrings`, `OrderBy`, `OrderByDescending`, `Skip`, `Take`, `IsPagingEnabled`. | Consumed by `SpecificationEvaluator`. |
| `BaseSpecification<T>` | Base class to build specifications. Provides `AddInclude`, `ApplyOrderBy`, `ApplyOrderByDescending`, `ApplyPaging`. | Inherit and configure in the constructor. |
| `SpecificationEvaluator` | Applies a specification to an `IQueryable<T>` (where + includes + order + paging). | `SpecificationEvaluator.GetQuery(query, spec)`. |
| `QueryExtension` | Static LINQ helpers: `ToPagination`, `ToPaginationAsync`, `WhereIf`, `OrderByIf`, `WhereContains`, `WhereIn`. | Call on any `IQueryable<T>`. |

**Specification example**
```csharp
public class ActiveOrdersSpec : BaseSpecification<Order>
{
    public ActiveOrdersSpec()
    {
        Criteria = o => !o.IsCancelled;
        AddInclude(o => o.Items);
        ApplyOrderByDescending(o => o.CreatedOn);
        ApplyPaging(0, 20);
    }
}

var query = SpecificationEvaluator.GetQuery(dbContext.Set<Order>(), new ActiveOrdersSpec());
```

**Query extensions**
```csharp
var result = await dbContext.Set<Order>()
    .WhereIf(!string.IsNullOrEmpty(status), o => o.Status == status)
    .WhereContains(o => o.Code, search)
    .WhereIn(o => o.CustomerId, customerIds)
    .OrderByIf(sortByDate, o => o.CreatedOn, descending: true)
    .ToPaginationAsync(page, pageSize);
```

---

## 9. Pagination

| Class | What it does | How to use |
|-------|--------------|------------|
| `PaginationResult<TResult>` | Record holding `PageCount`, `ItemsCount`, and `Items`. | Returned by pagination helpers. |
| `PaginationExtension` | Maps/projects a `PaginationResult` and computes `PageCount`. | `res.FromPagination(mappedItems)`, `items.ToPagination(count, pageSize)`. |

```csharp
PaginationResult<Order> page = await query.ToPaginationAsync(pageIndex, pageSize);
PaginationResult<OrderDto> dto = page.FromPagination(page.Items.Select(ToDto));
```

---

## 10. Dynamic DTO Builder

Builds dictionaries (or runtime types for Swagger) from aggregates, with support for ignoring
properties, conditional ignores, and computed/extra properties.

| Class | What it does | How to use |
|-------|--------------|------------|
| `DtoBuilder<T>` | Fluent builder for an `AggregateRootBase` `T`. Methods: `Ignore`, `IgnoreWhere`, `Add`, `ApplyProfile`, `ApplyProfilesFromRegistry`, `Build`, `BuildList`, `BuildType`, `BuildTypeList`. | Start from `aggregate.ToDtoBuilder()`. |
| `DtoFactory` | Extension `ToDtoBuilder<T>(this T aggregate)` that creates a `DtoBuilder<T>`. | `var dto = order.ToDtoBuilder().Ignore(o => o.Secret).Build();` |
| `DtoProfile<T>` | Abstract profile that configures a `DtoBuilder<T>` via `Configure`. | Inherit and register. |
| `DtoProfileRegistry` | Stores/looks up `DtoProfile<T>` instances; can scan an assembly. | `RegisterProfile(...)`, `RegisterProfilesFromAssembly(...)`, `GetProfilesFor<T>()`. |
| `TypeBuilderExtensions` | IL helper that emits a property + backing field on a `TypeBuilder` (used by `BuildType`). | Internal; not called directly. |

```csharp
var dto = order.ToDtoBuilder()
    .Ignore(o => o.InternalNotes)
    .IgnoreWhere(o => o.Status, o => o.Status == "Draft")
    .Add("Total", o => o.Items.Sum(i => i.Price))
    .Build();   // => Dictionary<string, object?>

// With a profile
public class OrderProfile : DtoProfile<Order>
{
    public override void Configure(DtoBuilder<Order> b)
        => b.Ignore(o => o.InternalNotes).Add("Total", o => o.Items.Sum(i => i.Price));
}
order.ToDtoBuilder().ApplyProfile(new OrderProfile()).Build();
```

---

## 11. Class Reference

### Domain (`DDD.BaseModels`)
- `BaseEntity` — base persisted entity (`Id`, `CreatedOn`, `UpdatedOn`).
- `EntityId` — strongly-typed GUID id with `Guid` interop.
- `ValueObject<T>` — structural-equality base for value objects.
- `IAggregateRoot` — aggregate contract (`Events`, `ClearEvents`).
- `AggregateRootBase` — `BaseEntity` + `IAggregateRoot` with `AddEvent`/`Events`/`ClearEvents`.
- `IDomainEvent` — domain event contract (`CreatedOn`).
- `IDomainEventHandler<T>` — handles one event type.
- `IDomainEventDispatcher` / `DomainEventDispatcher` — dispatches events to handlers.
- `PipelineExtensions` — `BeforeSaveChanges` dispatches aggregate events before commit.

### CUD (`DDD.BaseModels.Service`)
- `IBaseCud<TContext,TEntity>` / `BaseCud<TContext,TEntity>` — classic CUD + transactions.
- `CudTransactionOptions` — transaction options (`IsolationLevel`) for `BeginTransactionAsync` / `ExecuteInTransactionAsync`.
- `IFluentCud<TContext,TEntity>` / `FluentCud<TContext,TEntity>` — fluent CUD + event dispatch + transactions.
- `IFluentCudOperation<TContext,TEntity>` / `FluentCudOperation<TContext,TEntity>` — awaitable, chainable operation result with `DispatchEvent` overloads.

### Querying (`DDD.BaseModels.Service`)
- `ISpecification<T>` / `BaseSpecification<T>` — specification pattern.
- `SpecificationEvaluator` — applies a specification to an `IQueryable`.
- `QueryExtension` — `ToPagination`, `ToPaginationAsync`, `WhereIf`, `OrderByIf`, `WhereContains`, `WhereIn`.
- `PaginationResult<TResult>` / `PaginationExtension` — pagination result + mapping helpers.

### DTO (`DDD.BaseModels.Service`)
- `DtoBuilder<T>` / `DtoFactory` — dynamic DTO construction.
- `DtoProfile<T>` / `DtoProfileRegistry` — reusable DTO profiles.
- `TypeBuilderExtensions` — runtime type emission helper.

### Configuration (`DDD.BaseModels`)
- `DddConfig.AddDDDBaseServices()` — registers CUD services.
- `DddConfig.ConfigDDDEvents(assembly)` — registers the event dispatcher and handlers.

---

## 12. Migrating from IBaseCud

Phase 3 marks the 1.x persistence/event/registration surface `[Obsolete]` (warning only, never an
error in 1.x). Three diagnostic ids let you suppress per category while migrating:
`DDDOBS001` persistence API (`IBaseCud`, `IFluentCud`, `IFluentCudOperation`, `CudTransactionOptions`),
`DDDOBS002` event dispatch helpers (`PipelineExtensions`),
`DDDOBS003` registration helpers (`AddDDDBaseServices`, `ConfigDDDEvents`).
Everything marked is removed in 2.0. Domain types, specifications, pagination, DTO types,
`QueryExtension`/`SpecificationEvaluator`, and the §2 abstractions are **not** obsolete.

| Old call | New call |
|---|---|
| `IBaseCud.InsertAsync(entity)` | `ICrudService.AddAndSaveAsync(entity)`, or `IRepository.Add` + `IUnitOfWork.SaveChangesAsync` |
| `IBaseCud.UpdateAsync(tracked)` | mutate the tracked instance + `IUnitOfWork.SaveChangesAsync` (or `ICrudService.UpdateAndSaveAsync`) |
| `IBaseCud.UpdateAsync(detached)` | `ICrudService.UpdateDetachedAndSaveAsync` (explicit full-row overwrite) |
| `IBaseCud.DeleteAsync(id)` | `ICrudService.DeleteAndSaveAsync(id)`, or `IRepository.GetAsync` + `Remove` + save |
| `BeginTransactionAsync` / `CommitAsync` / `RollbackAsync` | `ITransactionRunner.ExecuteAsync(work)` |
| callback `UpdateAsync<TResult>(id, …)` / `InsertAsync<TResult>(…)` | plain handler code (below) |
| fluent `.DispatchEvent(...)` / `PipelineExtensions.BeforeSaveChanges` | raise events on the aggregate (`AddEvent` in behavior methods); dispatch happens after commit |
| `AddDDDBaseServices()` | `AddDddEntityFramework<TContext>()` |
| `ConfigDDDEvents(assembly)` | `AddDddBase(o => o.ScanAssemblies(assembly))` |

**Simple insert**

```csharp
// Before
await _cud.InsertAsync(order);

// After (simple CRUD entity)
var result = await crud.AddAndSaveAsync(order);
if (!result.IsSuccess) return BadRequest(result.Error);

// After (aggregate with behavior) — no implicit save anywhere
repository.Add(order);
await unitOfWork.SaveChangesAsync(ct);
```

**Update: tracked vs detached**

```csharp
// Before: one UpdateAsync for both cases (blind full-row overwrite when detached)
await _cud.UpdateAsync(order);

// After: tracked instance — mutate it, tracking detects the change
order.ChangeQuantity(3);
await unitOfWork.SaveChangesAsync(ct);        // or crud.UpdateAndSaveAsync(order)

// After: detached instance — explicitly named full-row path
await crud.UpdateDetachedAndSaveAsync(order);
```

**Delete by id**

```csharp
// Before (object id, missing id silently succeeded)
await _cud.DeleteAsync(order.Id);

// After (typed EntityId; missing id is NotFound, not silent success)
var result = await crud.DeleteAndSaveAsync(order.Id);
if (result.Error?.Kind == ErrorKind.NotFound) return NotFound();
```

**Transaction**

```csharp
// Before: manual pairing via _autoSave state
await _cud.BeginTransactionAsync();
await _cud.InsertAsync(order);
await _cud.CommitAsync();

// After: one runner call owns begin/work/save/commit (joining an ambient
// transaction instead of nesting when one is already active)
return await runner.ExecuteAsync(async token =>
{
    repository.Add(order);
    return Result.Success(order.Id.Value);
}, cancellationToken: ct);
```

**Callback `UpdateAsync<TResult>` → five-line handler**

```csharp
// Before
var result = await _cud.UpdateAsync(id,
    notFound: () => Result.Failure(Error.NotFound("Order.NotFound", "Missing.")),
    final: updated => updated is null ? Result.Failure(...) : Result.Success(updated.Id),
    update: order => { order.ChangeQuantity(3); return order; });

// After
var order = await repository.GetAsync(id, ct);
if (order is null) return Result.Failure(Error.NotFound("Order.NotFound", "Missing."));
order.ChangeQuantity(3);
await unitOfWork.SaveChangesAsync(ct);
return Result.Success(order.Id.Value);
```

**Fluent `DispatchEvent` → raise on the aggregate**

```csharp
// Before: dispatches immediately, before commit (and again via the pipeline if both are used)
await _fluent.AddAsync(order).DispatchEvent(() => new OrderCreatedEvent(order.Id));

// After: raise in the behavior method; the unit of work dispatches once, after commit
public class Order : AggregateRootBase
{
    public void MarkPlaced() { /* ... */ AddEvent(new OrderCreatedEvent(Id)); }
}
// handler/service: order.MarkPlaced(); repository.Add(order); await unitOfWork.SaveChangesAsync(ct);
```

**Behavior differences to expect**

- `bool false` splits in two: expected business failures come back as `Result`/`Error`
  (`NotFound`, `Validation`, `Conflict`, ...); unexpected failures and cancellation **throw**
  instead of returning `false`.
- Deleting a missing id is now `ErrorKind.NotFound`, not silent success.
- Tracked update no longer calls `Update()`; detached full-row overwrite must be named
  (`UpdateDetachedAndSaveAsync`) and throws `InvalidOperationException` if you pass a detached
  instance to the tracked path.
- Events fire **once, after commit**, never before it. A handler failure after commit throws
  `DomainEventDispatchException` (`Committed == true`): the data is written, so do not blindly
  retry the operation — drain retained events with `DispatchPendingEventsAsync()`.
- Only a concurrency-token conflict maps to `ErrorKind.Conflict`; other database errors
  (including unique-constraint violations) propagate as exceptions.
- Registration helpers are idempotent, and a second `AddDddEntityFramework<TOther>()` with a
  different context type now throws (one DDD EF context per provider).

## Notes & Conventions
- All CUD services are **scoped**; resolve them per request.
- `EntityId` is implicitly convertible from `Guid`, so you can pass a `Guid` wherever an `EntityId` is expected.
- Domain events are dispatched through the registered `IDomainEventDispatcher`; use
  `PipelineExtensions.BeforeSaveChanges` to automate dispatch on save.
- Transactions are first-class and require no external Unit-of-Work or repository-state type.
