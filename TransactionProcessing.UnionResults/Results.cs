
namespace TransactionProcessing.UnionResults;

public union Result(Success, Error, ErrorList);

public union Result<T>(Success<T>, Error, ErrorList)
{
    /// <summary>Gets the successful value, including null when the success payload is null.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure or is uninitialised.</exception>
    public T Data => Value is Success<T> success
        ? success.Value
        : throw new InvalidOperationException("Data is only available for a successful result.");
}

public sealed record Success();

/// <summary>Provides access to a successful payload when its type is known only at runtime.</summary>
public interface IResultSuccess
{
    object? Value { get; }
}

public sealed record Success<T>(T Value) : IResultSuccess
{
    object? IResultSuccess.Value => Value;
}

public sealed record Error(ErrorType ErrorType, String Message);

public sealed class ErrorList : IReadOnlyList<Error> {
    private readonly Error[] Errors;

    public ErrorList(IEnumerable<Error> errors) {
        ArgumentNullException.ThrowIfNull(errors);
        this.Errors = errors.ToArray();
        if (this.Errors.Length == 0)
            throw new ArgumentException("An error list must contain at least one error.", nameof(errors));
        if (this.Errors.Any(static error => error is null))
            throw new ArgumentException("An error list cannot contain null errors.", nameof(errors));
        ErrorType = this.Errors[0].ErrorType;
        if (this.Errors.Any(error => error.ErrorType != ErrorType))
            throw new ArgumentException("All errors in an error list must have the same category.", nameof(errors));
    }

    public ErrorType ErrorType { get; }
    public int Count => this.Errors.Length;
    public Error this[int index] => this.Errors[index];
    public IEnumerator<Error> GetEnumerator() => ((IEnumerable<Error>)this.Errors).GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this.Errors.GetEnumerator();
}

public enum ErrorType {
    Validation,
    NotFound,
    Unauthorized,
    Forbidden,
    Conflict,
    Failure,
    Critical,
    Unknown
}

public static class Results {
    internal static readonly Error Uninitialized = new(ErrorType.Critical, "An uninitialized result has no outcome.");
    internal static readonly Error MissingError = new(ErrorType.Critical, "A failed result requires an error.");

    public static Result Success() => new global::TransactionProcessing.UnionResults.Success();
    public static Result<T> Success<T>(T value) => new Success<T>(value);

    public static Error Invalid(string message) => new(ErrorType.Validation, message);
    public static ErrorList Invalid(params string[] messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return new ErrorList(messages.Select(static message => new Error(ErrorType.Validation, message)));
    }

    public static Error Conflict(string message) => new(ErrorType.Conflict, message);
    public static Error Critical(string message) => new(ErrorType.Critical, message);
    public static Error Failure(string message) => new(ErrorType.Failure, message);
    public static Error Forbidden(string message) => new(ErrorType.Forbidden, message);
    public static Error NotFound(string message) => new(ErrorType.NotFound, message);
    public static Error Unauthorized(string message) => new(ErrorType.Unauthorized, message);
    public static Error Unknown(string message) => new(ErrorType.Unknown, message);

    // Existing creation helpers remain available for gradual migration.
    public static Result Ok() => Success();
    public static Result<T> Ok<T>(T value) => Success(value);
    public static Result Fail(Error? error) => error ?? MissingError;
    public static Result Fail(ErrorList? errors) => errors is null ? Fail(MissingError) : new Result(errors);
    public static Result Validation(string message) => Invalid(message);
    public static Result Fail(string message) => Failure(message);
}
