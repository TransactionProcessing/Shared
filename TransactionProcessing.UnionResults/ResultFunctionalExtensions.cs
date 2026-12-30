namespace TransactionProcessing.UnionResults;

public static partial class ResultFunctionalExtensions {
    private static TResult Capture<TResult>(Func<TResult> callback, Func<Error, TResult> onError) {
        try {
            return callback();
        }
        catch (Exception exception) when (exception is not OperationCanceledException) {
            return onError(new Error(ErrorType.Critical, exception.Message));
        }
    }

    private static async Task<TResult> CaptureAsync<TResult>(Func<Task<TResult>> callback, Func<Error, TResult> onError,
        CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        try {
            return await callback().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException) {
            return onError(new Error(ErrorType.Critical, exception.Message));
        }
    }

    // MAP: transform a generic success value.
    public static Result<TOut> Map<TIn, TOut>(this Result<TIn> result, Func<TIn, TOut> map) {
        ArgumentNullException.ThrowIfNull(map);
        return result.Value switch {
            Success<TIn> success => Capture(() => Results.Ok(map(success.Value)), static error => error),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    // BIND: generic -> generic, generic -> non-generic, non-generic -> generic, non-generic -> non-generic.
    public static Result<TOut> Bind<TIn, TOut>(this Result<TIn> result, Func<TIn, Result<TOut>> bind) {
        ArgumentNullException.ThrowIfNull(bind);
        return result.Value switch {
            Success<TIn> success => Capture(() => bind(success.Value), static error => error),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    public static Result Bind<TIn>(this Result<TIn> result, Func<TIn, Result> bind) {
        ArgumentNullException.ThrowIfNull(bind);
        return result.Value switch {
            Success<TIn> success => Capture(() => bind(success.Value), static error => error),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    public static Result<TOut> Bind<TOut>(this Result result, Func<Result<TOut>> bind) {
        ArgumentNullException.ThrowIfNull(bind);
        return result.Value switch {
            Success => Capture(bind, static error => error),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    public static Result Bind(this Result result, Func<Result> bind) {
        ArgumentNullException.ThrowIfNull(bind);
        return result.Value switch {
            Success => Capture(bind, static error => error),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    // MATCH: inspect success and failure. Error is normalized to a one-item read-only list.
    public static TOut Match<TIn, TOut>(this Result<TIn> result,
        Func<TIn, TOut> onSuccess, Func<IReadOnlyList<Error>, TOut> onFailure) {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return result.Value switch {
            Success<TIn> success => onSuccess(success.Value),
            Error error => onFailure([error]),
            ErrorList errors => onFailure(errors),
            _ => onFailure([Results.Uninitialized])
        };
    }

    public static TOut Match<TOut>(this Result result,
        Func<TOut> onSuccess, Func<IReadOnlyList<Error>, TOut> onFailure) {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return result.Value switch {
            Success => onSuccess(),
            Error error => onFailure([error]),
            ErrorList errors => onFailure(errors),
            _ => onFailure([Results.Uninitialized])
        };
    }

    // TAP: execute a success-only side effect, preserving the result.
    public static Result<T> Tap<T>(this Result<T> result, Action<T> action) {
        ArgumentNullException.ThrowIfNull(action);
        return result.Value switch {
            Success<T> success => Capture(() => {
                action(success.Value);
                return result;
            }, static error => error),
            Error or ErrorList => result,
            _ => Results.Uninitialized
        };
    }

    public static Result Tap(this Result result, Action action) {
        ArgumentNullException.ThrowIfNull(action);
        return result.Value switch {
            Success => Capture(() => {
                action();
                return result;
            }, static error => error),
            Error or ErrorList => result,
            _ => Results.Uninitialized
        };
    }

    // ENSURE: evaluate predicates only for successful results.
    public static Result<T> Ensure<T>(this Result<T> result, Func<T, bool> predicate, Error error) {
        ArgumentNullException.ThrowIfNull(predicate);
        return result.Value switch {
            Success<T> success => Capture<Result<T>>(
                () => predicate(success.Value) ? result : error ?? Results.MissingError, static failure => failure),
            Error or ErrorList => result,
            _ => Results.Uninitialized
        };
    }

    public static Result Ensure(this Result result, Func<bool> predicate, Error error) {
        ArgumentNullException.ThrowIfNull(predicate);
        return result.Value switch {
            Success => Capture<Result>(
                () => predicate() ? result : error ?? Results.MissingError, static failure => failure),
            Error or ErrorList => result,
            _ => Results.Uninitialized
        };
    }

    /// <summary>Transforms errors without changing the single-error or error-list case.</summary>
    /// <exception cref="ArgumentException">Mapped errors in a list have different categories.</exception>
    public static Result<T> MapError<T>(this Result<T> result, Func<Error, Error> map) {
        ArgumentNullException.ThrowIfNull(map);
        if (result.Value is ErrorList errors) {
            var mapped = MapErrors(errors, map);
            if (mapped.Failure is not null) return mapped.Failure;
            return new ErrorList(mapped.Errors!);
        }
        return result.Value switch {
            Success<T> => result,
            Error error => Capture(() => map(error) ?? Results.MissingError, static failure => failure),
            _ => Results.Uninitialized
        };
    }

    /// <inheritdoc cref="MapError{T}(Result{T}, Func{Error, Error})"/>
    public static Result MapError(this Result result, Func<Error, Error> map) {
        ArgumentNullException.ThrowIfNull(map);
        if (result.Value is ErrorList errors) {
            var mapped = MapErrors(errors, map);
            if (mapped.Failure is not null) return mapped.Failure;
            return new ErrorList(mapped.Errors!);
        }
        return result.Value switch {
            Success => result,
            Error error => Capture(() => map(error) ?? Results.MissingError, static failure => failure),
            _ => Results.Uninitialized
        };
    }

    private static (Error[]? Errors, Error? Failure) MapErrors(ErrorList errors, Func<Error, Error> map)
        => Capture<(Error[]?, Error?)>(() => (errors.Select(map).ToArray(), null), static failure => (null, failure));
}
