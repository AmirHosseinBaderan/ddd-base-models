using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DDD.BaseModels.EntityFrameworkCore;

/// <summary>Stateless, thread-safe save interceptor implementing the opt-in
/// <see cref="DddEntityFrameworkOptions"/> features. Attach via
/// <see cref="DddEfServiceCollectionExtensions.AddDddInterceptors"/> on the
/// consumer's <c>AddDbContext</c> call. Per save it stamps audit fields
/// (UTC via the injected <see cref="TimeProvider"/>), converts Deletes of
/// <see cref="ISoftDeletable"/> entities to modifications, and rotates
/// <see cref="IHasConcurrencyToken"/> values. Flags that are off are skipped.</summary>
public sealed class DddSaveChangesInterceptor(
    DddEntityFrameworkOptions options, TimeProvider timeProvider) : SaveChangesInterceptor
{
    /// <summary>Convenience constructor using the system clock.</summary>
    /// <param name="options">Feature switches.</param>
    public DddSaveChangesInterceptor(DddEntityFrameworkOptions options)
        : this(options, TimeProvider.System)
    {
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null)
            Apply(eventData.Context);

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is not null)
            Apply(eventData.Context);

        return base.SavingChanges(eventData, result);
    }

    private void Apply(DbContext context)
    {
        if (!options.EnableAuditing && !options.EnableSoftDelete && !options.EnableConcurrencyToken)
            return;

        var now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (var entry in context.ChangeTracker.Entries().ToList())
        {
            var entity = entry.Entity;

            // Soft-delete conversion first, so audit stamping below sees Modified.
            if (options.EnableSoftDelete
                && entity is ISoftDeletable softDeletable
                && entry.State == EntityState.Deleted)
            {
                entry.State = EntityState.Modified;
                softDeletable.IsDeleted = true;
            }

            if (options.EnableAuditing && entity is IAuditable auditable)
            {
                if (entry.State == EntityState.Added)
                    auditable.CreatedOn = now;
                else if (entry.State == EntityState.Modified)
                    auditable.UpdatedOn = now;
            }

            if (options.EnableConcurrencyToken && entity is IHasConcurrencyToken tokenHolder)
            {
                if (entry.State == EntityState.Added && string.IsNullOrEmpty(tokenHolder.ConcurrencyToken))
                    tokenHolder.ConcurrencyToken = NewToken();
                else if (entry.State == EntityState.Modified)
                    tokenHolder.ConcurrencyToken = NewToken();
            }
        }
    }

    private static string NewToken() => Guid.NewGuid().ToString("N");
}
