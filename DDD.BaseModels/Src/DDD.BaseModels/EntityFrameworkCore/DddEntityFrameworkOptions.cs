namespace DDD.BaseModels.EntityFrameworkCore;

/// <summary>Opt-in feature switches for the EF adapter's save interceptor.
/// Every flag defaults to off: with all flags off,
/// <see cref="DddEfServiceCollectionExtensions.AddDddInterceptors"/> attaches
/// nothing and stock EF behavior applies.</summary>
public sealed class DddEntityFrameworkOptions
{
    /// <summary>Stamp <see cref="IAuditable.CreatedOn"/> on insert and
    /// <see cref="IAuditable.UpdatedOn"/> on update (UTC via TimeProvider).</summary>
    public bool EnableAuditing { get; set; }

    /// <summary>Convert deletes of <see cref="ISoftDeletable"/> entities into
    /// modifications with <see cref="ISoftDeletable.IsDeleted"/> set. Pair with
    /// a query filter (see <c>ApplyDddSoftDeleteFilters</c>).</summary>
    public bool EnableSoftDelete { get; set; }

    /// <summary>Rotate <see cref="IHasConcurrencyToken.ConcurrencyToken"/> on
    /// update (and seed it on insert) so stale saves conflict.</summary>
    public bool EnableConcurrencyToken { get; set; }
}
