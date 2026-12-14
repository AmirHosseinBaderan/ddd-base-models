---
name: add-domain-event
description: Adds a domain event (IDomainEvent), an aggregate raise via AddEvent, and an IDomainEventHandler<T> with correct DI/scope wiring and dispatch via PipelineExtensions.BeforeSaveChanges or fluent DispatchEvent. Use when adding events, handlers, or fixing event dispatch.
---

# Add Domain Event

Three moving parts: the event type, the handler, and the raise/dispatch site.
Reference implementation: `Sample`, `SampleEvent`, `SampleEventHandler` in
`Src/Test/Infrastructure/TestInfrastructure.cs`, tested in
`Src/Test/Events/EventTests.cs` and `Src/Test/Cud/FluentCudTests.cs`.

## 1. Define the event

Implement `IDomainEvent` (`Models/IDomainEvent.cs` — only `DateTime CreatedOn { get; set; }`).
Test style is a record with init properties:

```csharp
public record SampleEvent : IDomainEvent
{
    public DateTime CreatedOn { get; set; }
    public EntityId? SampleId { get; init; }
}
```

Name it `<Aggregate><PastTenseFact>` (e.g. `OrderShippedEvent`). Carry ids/payload,
not the whole aggregate.

## 2. Raise it from the aggregate

Aggregates inherit `AggregateRootBase` (`Models/AggregateRootBase.cs`). `AddEvent`
is `protected` — call it inside behavior methods, never from outside:

```csharp
public void Ship()
{
    // ... business logic ...
    AddEvent(new OrderShippedEvent { SampleId = Id });
}
```

Collected events are exposed via `Events` and emptied by `ClearEvents()`.
EF mapping must ignore them (see `TestInfrastructure.cs:71`: `builder.Ignore(s => s.Events)`).

## 3. Write the handler

Implement `IDomainEventHandler<T>` (`Event/DomainEvent.cs:3-6`):

```csharp
public class SampleEventHandler : IDomainEventHandler<SampleEvent>
{
    public Task HandleAsync(SampleEvent domainEvent, CancellationToken ct = default)
    {
        // recording/side effect here
        return Task.CompletedTask;
    }
}
```

Handlers are resolved per dispatch from a **scoped** provider
(`DomainEventDispatcher.DispatchAsync` creates a scope and uses `dynamic` dispatch),
so handlers may depend on scoped services such as the consumer `DbContext`.

## 4. Register (consumer wiring — do not hardcode in this library)

Consumers call `ConfigDDDEvents(typeof(Program).Assembly)` (`Config.cs:17-24`),
which registers the singleton `IDomainEventDispatcher` and assembly-scans for
concrete `IDomainEventHandler<T>` implementations, registering each as scoped.
Your handler must be a public, non-abstract class in the scanned assembly implementing
the closed interface — that is the entire registration contract. `AddDDDBaseServices()`
is separate and only registers the CUD services; both calls are required
(see README §1).

## 5. Choose exactly one dispatch path per logical event

- **On save (aggregate events):** consumer calls
  `await dbContext.BeforeSaveChanges(dispatcher, ct)` inside its `SaveChangesAsync`
  override (`Event/Pipeline.cs`). It collects events from tracked
  `AggregateRootBase` entities, **clears them before dispatching**, then dispatches
  in one batch. A handler exception therefore loses the events — handlers should
  not rely on retry from the aggregate.
- **After a CUD operation (fluent):** chain `.DispatchEvent(() => new MyEvent())`
  (success-only), `DispatchEventIf(condition, …)` (success + condition), or
  `DispatchEvent(success => …)` (always). These fire before any `CommitAsync`.
- **Never both for the same logical event** — that double-dispatches.

## 6. Tests

- Dispatcher: `DbHelper.CreateDispatcherProvider()` + `DispatchAsync` → assert
  `SampleEventHandler.CallCount == 1` and `LastEvent` (pattern in `Events/EventTests.cs:10-21`).
- Pipeline: `sample.Raise(new SampleEvent())`, add to context,
  `BeforeSaveChanges` → assert handler called once **and** `sample.Events` empty.
- Fluent: use `FluentFixture`, `SampleEventHandler.Reset()` first, assert dispatch
  counts per overload incl. the false-condition and on-result cases.
- Always reset static counters first; tests are sequential by assembly setting.

## Checklist

- [ ] Event implements `IDomainEvent`, carries ids not aggregates
- [ ] Raised via protected `AddEvent(...)` inside an aggregate behavior method
- [ ] Handler is public/non-abstract `IDomainEventHandler<T>` in a scanned assembly
- [ ] Exactly one dispatch path chosen (pipeline *or* fluent), no double-dispatch
- [ ] `Events` ignored in EF mapping; `SampleEventHandler.Reset()` in tests
- [ ] Tests cover dispatcher, pipeline clearing, and relevant fluent overloads
