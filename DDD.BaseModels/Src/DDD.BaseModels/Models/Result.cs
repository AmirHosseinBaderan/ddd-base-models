namespace DDD.BaseModels;

/// <summary>Classifies an <see cref="Error"/> so consumers can map it
/// mechanically (for example to HTTP status codes) without parsing messages.</summary>
public enum ErrorKind
{
    /// <summary>Unexpected failure. Maps naturally to 500.</summary>
    Failure,

    /// <summary>The requested entity or resource does not exist. Maps naturally to 404.</summary>
    NotFound,

    /// <summary>Input failed validation. Maps naturally to 422.</summary>
    Validation,

    /// <summary>The operation conflicts with current state (including a
    /// concurrency-token conflict). Maps naturally to 409.</summary>
    Conflict,

    /// <summary>The caller is not authenticated or not authorized. Maps naturally to 401.</summary>
    Unauthorized,
}

/// <summary>An expected business failure returned inside a <see cref="Result"/>
/// or <see cref="Result{T}"/>. Unexpected failures are exceptions, never Errors.</summary>
/// <param name="Kind">Machine-readable classification.</param>
/// <param name="Code">Stable machine-readable code (for example <c>"Order.NotFound"</c>).</param>
/// <param name="Message">Human-readable description.</param>
/// <param name="FieldErrors">Optional per-field validation messages; only
/// meaningful for <see cref="ErrorKind.Validation"/>.</param>
public sealed record Error(
    ErrorKind Kind,
    string Code,
    string Message,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null)
{
    /// <summary>Creates a <see cref="ErrorKind.NotFound"/> error.</summary>
    /// <param name="code">Stable machine-readable code.</param>
    /// <param name="message">Human-readable description.</param>
    /// <returns>The error.</returns>
    public static Error NotFound(string code, string message)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(message);
        return new Error(ErrorKind.NotFound, code, message);
    }

    /// <summary>Creates a <see cref="ErrorKind.Validation"/> error.</summary>
    /// <param name="code">Stable machine-readable code.</param>
    /// <param name="message">Human-readable description.</param>
    /// <param name="fieldErrors">Optional per-field validation messages.</param>
    /// <returns>The error.</returns>
    public static Error Validation(string code, string message,
        IReadOnlyDictionary<string, string[]>? fieldErrors = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(message);
        return new Error(ErrorKind.Validation, code, message, fieldErrors);
    }

    /// <summary>Creates a <see cref="ErrorKind.Conflict"/> error.</summary>
    /// <param name="code">Stable machine-readable code.</param>
    /// <param name="message">Human-readable description.</param>
    /// <returns>The error.</returns>
    public static Error Conflict(string code, string message)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(message);
        return new Error(ErrorKind.Conflict, code, message);
    }

    /// <summary>Creates an <see cref="ErrorKind.Unauthorized"/> error.</summary>
    /// <param name="code">Stable machine-readable code.</param>
    /// <param name="message">Human-readable description.</param>
    /// <returns>The error.</returns>
    public static Error Unauthorized(string code, string message)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(message);
        return new Error(ErrorKind.Unauthorized, code, message);
    }

    /// <summary>Creates a <see cref="ErrorKind.Failure"/> error.</summary>
    /// <param name="code">Stable machine-readable code.</param>
    /// <param name="message">Human-readable description.</param>
    /// <returns>The error.</returns>
    public static Error Failure(string code, string message)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(message);
        return new Error(ErrorKind.Failure, code, message);
    }
}

/// <summary>Outcome of an operation that yields no value: either success, or a
/// failure carrying exactly one <see cref="Error"/>. Invariant: a success has
/// no error and a failure always has one. Cancellation and unexpected failures
/// are exceptions and never return as a failed Result.</summary>
public sealed class Result
{
    private Result(bool isSuccess, Error? error)
    {
        IsSuccess = isSuccess;
        Error = error;
    }

    /// <summary>True when the operation succeeded.</summary>
    public bool IsSuccess { get; }

    /// <summary>The failure detail; null on success, never null on failure.</summary>
    public Error? Error { get; }

    /// <summary>Creates a successful result.</summary>
    /// <returns>The result.</returns>
    public static Result Success() => new(true, null);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The failure detail (required).</param>
    /// <returns>The result.</returns>
    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(false, error);
    }
}

/// <summary>Outcome of an operation that yields a <typeparamref name="T"/>:
/// either success carrying the value, or a failure carrying exactly one
/// <see cref="Error"/>. Invariant: a success has no error and a failure always
/// has one (and its <see cref="Value"/> is default). There is deliberately no
/// implicit conversion from <typeparamref name="T"/>: success is explicit.</summary>
/// <typeparam name="T">The success payload type.</typeparam>
public sealed class Result<T>
{
    private Result(bool isSuccess, T? value, Error? error)
    {
        IsSuccess = isSuccess;
        Value = value;
        Error = error;
    }

    /// <summary>True when the operation succeeded.</summary>
    public bool IsSuccess { get; }

    /// <summary>The success payload; default when the result is a failure.</summary>
    public T? Value { get; }

    /// <summary>The failure detail; null on success, never null on failure.</summary>
    public Error? Error { get; }

    /// <summary>Creates a successful result carrying <paramref name="value"/>.</summary>
    /// <param name="value">The success payload.</param>
    /// <returns>The result.</returns>
    public static Result<T> Success(T value) => new(true, value, null);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The failure detail (required).</param>
    /// <returns>The result.</returns>
    public static Result<T> Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(false, default, error);
    }
}
