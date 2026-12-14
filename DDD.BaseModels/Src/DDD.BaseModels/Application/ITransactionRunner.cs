using System.Data;

namespace DDD.BaseModels.Application;

/// <summary>Options for <see cref="ITransactionRunner"/> executions.</summary>
public sealed record TransactionOptions
{
    /// <summary>Shared default options (provider-default isolation).</summary>
    public static TransactionOptions Default { get; } = new();

    /// <summary>Isolation level for a transaction started by the runner;
    /// null means the provider default. Ignored when joining an existing
    /// transaction.</summary>
    public IsolationLevel? IsolationLevel { get; init; }
}

/// <summary>Runs work inside a transaction and returns its
/// <see cref="Result"/>. Binding rules (EF implementation):
/// <para>(a) If a transaction is already active, the work runs directly —
/// no execution strategy, no commit or rollback ownership, and never any
/// event dispatch; the outermost owner's commit is the dispatch point.</para>
/// <para>(b) Otherwise the whole unit — begin transaction, work,
/// <c>SaveChangesAsync</c>, commit — runs inside ONE execution-strategy
/// <c>ExecuteAsync</c> call, so retrying providers can retry begin+commit
/// together.</para>
/// <para>(c) On each retry attempt the ChangeTracker is cleared before
/// re-running the work. The work delegate must therefore create/track its
/// aggregates inside the delegate on every attempt; entities captured from
/// outside would be detached by the clear and silently not saved. Aggregates
/// must be loaded inside the delegate, and retry may re-run the delegate.</para>
/// <para>(d) The runner always calls <c>SaveChangesAsync</c> after the work
/// succeeds (before commit); a failed <see cref="Result"/> from the work
/// rolls back without saving.</para>
/// <para>(e) When the work throws or returns a failed Result, the runner
/// rolls back AND clears the ChangeTracker, so a later save cannot resurrect
/// rolled-back changes. An empty transaction commits successfully.</para>
/// <para>Handlers dispatched after commit run in a fresh DI scope with their
/// own DbContext and transaction. See <see cref="IUnitOfWork"/> for the full
/// event-dispatch and failure contract.</para></summary>
public interface ITransactionRunner
{
    /// <summary>Runs <paramref name="work"/> per the rules on
    /// <see cref="ITransactionRunner"/>. A failed Result rolls back and is
    /// returned; exceptions roll back and propagate.</summary>
    /// <param name="work">The transactional work; must be re-runnable (rule c).</param>
    /// <param name="options">Optional transaction options.</param>
    /// <param name="cancellationToken">Cancellation token (also passed to the work).</param>
    /// <returns>The work's result.</returns>
    Task<Result> ExecuteAsync(
        Func<CancellationToken, Task<Result>> work,
        TransactionOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="work"/> per the rules on
    /// <see cref="ITransactionRunner"/>. A failed Result rolls back and is
    /// returned; exceptions roll back and propagate.</summary>
    /// <typeparam name="T">The success payload type.</typeparam>
    /// <param name="work">The transactional work; must be re-runnable (rule c).</param>
    /// <param name="options">Optional transaction options.</param>
    /// <param name="cancellationToken">Cancellation token (also passed to the work).</param>
    /// <returns>The work's result.</returns>
    Task<Result<T>> ExecuteAsync<T>(
        Func<CancellationToken, Task<Result<T>>> work,
        TransactionOptions? options = null,
        CancellationToken cancellationToken = default);
}
