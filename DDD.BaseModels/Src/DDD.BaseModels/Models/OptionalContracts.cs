namespace DDD.BaseModels;

/// <summary>Optional audit-stamp contract. Entities implementing it get
/// <see cref="CreatedOn"/> stamped on insert and <see cref="UpdatedOn"/> on
/// update by the opt-in EF saver interceptor (<c>EnableAuditing</c>); with the
/// option off, nothing stamps and values stay whatever the consumer sets.
/// <see cref="BaseEntity"/> already carries both fields.</summary>
public interface IAuditable
{
    /// <summary>Creation timestamp (UTC when stamped by the library).</summary>
    DateTime CreatedOn { get; set; }

    /// <summary>Last-update timestamp (UTC when stamped by the library).</summary>
    DateTime? UpdatedOn { get; set; }
}

/// <summary>Optional soft-delete contract. When soft delete is enabled, the
/// EF saver interceptor converts a <c>Deleted</c> entry into a modification
/// with <see cref="IsDeleted"/> set, and the model conventions add a query
/// filter excluding deleted rows. With the option off, deletes stay hard.</summary>
public interface ISoftDeletable
{
    /// <summary>True when the entity has been soft-deleted.</summary>
    bool IsDeleted { get; set; }
}

/// <summary>Optional optimistic-concurrency contract. The model conventions
/// mark the implementing property as a concurrency token, the saver
/// interceptor rotates it on update, and a token mismatch surfaces as a
/// concurrency exception that <c>ICrudService</c> maps to
/// <see cref="ErrorKind.Conflict"/>.</summary>
public interface IHasConcurrencyToken
{
    /// <summary>The current concurrency token value.</summary>
    string? ConcurrencyToken { get; set; }
}
