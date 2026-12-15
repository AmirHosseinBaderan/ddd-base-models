namespace DDD.BaseModels;

[Obsolete("Use IUnitOfWork.SaveChangesAsync (post-commit dispatch) instead of PipelineExtensions.BeforeSaveChanges. See README: Migrating from IBaseCud.", false, DiagnosticId = "DDDOBS002")]
public static class PipelineExtensions
{
    /// <summary>
    /// Dispatches pending events of tracked aggregates in one batch, then
    /// clears them. Events are cleared only after a successful dispatch:
    /// if a handler throws, the exception propagates and the aggregates
    /// keep their events so the caller can retry.
    /// </summary>
    /// <remarks>
    /// Double-dispatch risk: fluent <c>DispatchEvent*</c> calls dispatch
    /// immediately after each CUD operation, before commit. Dispatching the
    /// same logical event through both fluent dispatch and this pipeline
    /// sends it twice. Choose exactly one dispatch path per logical event.
    /// The unified post-commit dispatch design replaces both paths (see
    /// <c>docs/refactor-proposal.md</c>).
    /// </remarks>
    public static async Task BeforeSaveChanges(this DbContext dbContext, IDomainEventDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var entitiesWithEvents = dbContext.ChangeTracker
            .Entries<AggregateRootBase>()
            .Where(e => e.Entity.Events.Any())
            .Select(e => e.Entity)
            .ToList();

        var allEvents = entitiesWithEvents.SelectMany(e => e.Events).ToList();

        if (allEvents.Any())
            await dispatcher.DispatchAsync(allEvents, cancellationToken);

        foreach (var entity in entitiesWithEvents)
            entity.ClearEvents();
    }
}