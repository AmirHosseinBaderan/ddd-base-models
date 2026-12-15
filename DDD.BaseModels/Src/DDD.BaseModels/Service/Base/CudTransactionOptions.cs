using System.Data;

namespace DDD.BaseModels.Service;

/// <summary>
/// Options used when a CUD transaction is started, either explicitly via
/// <see cref="IBaseCud{TContext,TEntity}.BeginTransactionAsync(CudTransactionOptions, CancellationToken)"/>
/// or implicitly by the scoped
/// <see cref="IBaseCud{TContext,TEntity}.ExecuteInTransactionAsync(Func{Task{bool}}, CudTransactionOptions, CancellationToken)"/>
/// helpers.
/// </summary>
/// <example>
/// <code>
/// await cud.ExecuteInTransactionAsync(
///     async () => { await cud.InsertAsync(order); return true; },
///     new CudTransactionOptions { IsolationLevel = IsolationLevel.Serializable });
/// </code>
/// </example>
[Obsolete("Use TransactionOptions with ITransactionRunner instead of CudTransactionOptions. See README: Migrating from IBaseCud.", false, DiagnosticId = "DDDOBS001")]
public sealed record CudTransactionOptions
{
    /// <summary>
    /// The isolation level passed to EF Core when the transaction begins.
    /// <c>null</c> (the default) lets the database provider choose its default.
    /// Not every provider supports every level; an unsupported level surfaces the
    /// provider's exception (e.g. SQLite rejects <see cref="IsolationLevel.Chaos"/>
    /// and <see cref="IsolationLevel.Snapshot"/>).
    /// </summary>
    public IsolationLevel? IsolationLevel { get; init; }

    /// <summary>A shared default instance: provider-default isolation level.</summary>
    public static CudTransactionOptions Default { get; } = new();
}
