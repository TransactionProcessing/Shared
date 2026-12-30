namespace TransactionProcessing.UnionResults;

public static partial class ResultFunctionalExtensions {
    // ASYNC OPERATORS: asynchronous delegates on synchronous Result receivers.
    public static async Task<Result<TOut>> MapAsync<TIn, TOut>(this Result<TIn> result,
        Func<TIn, Task<TOut>> map, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(map);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Value switch {
            Success<TIn> success => await CaptureAsync(async () => Results.Ok(await map(success.Value).ConfigureAwait(false)),
                static error => error, cancellationToken).ConfigureAwait(false),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    public static async Task<Result<TOut>> BindAsync<TIn, TOut>(this Result<TIn> result,
        Func<TIn, Task<Result<TOut>>> bind, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(bind);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Value switch {
            Success<TIn> success => await CaptureAsync(() => bind(success.Value), static error => error, cancellationToken).ConfigureAwait(false),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    public static async Task<Result> BindAsync<TIn>(this Result<TIn> result,
        Func<TIn, Task<Result>> bind, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(bind);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Value switch {
            Success<TIn> success => await CaptureAsync(() => bind(success.Value), static error => error, cancellationToken).ConfigureAwait(false),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    public static async Task<Result<TOut>> BindAsync<TOut>(this Result result,
        Func<Task<Result<TOut>>> bind, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(bind);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Value switch {
            Success => await CaptureAsync(bind, static error => error, cancellationToken).ConfigureAwait(false),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    public static async Task<Result> BindAsync(this Result result, Func<Task<Result>> bind, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(bind);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Value switch {
            Success => await CaptureAsync(bind, static error => error, cancellationToken).ConfigureAwait(false),
            Error error => error,
            ErrorList errors => errors,
            _ => Results.Uninitialized
        };
    }

    public static async Task<TOut> MatchAsync<TIn, TOut>(this Result<TIn> result,
        Func<TIn, Task<TOut>> onSuccess, Func<IReadOnlyList<Error>, Task<TOut>> onFailure) {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return result.Value switch {
            Success<TIn> success => await onSuccess(success.Value).ConfigureAwait(false),
            Error error => await onFailure([error]).ConfigureAwait(false),
            ErrorList errors => await onFailure(errors).ConfigureAwait(false),
            _ => await onFailure([Results.Uninitialized]).ConfigureAwait(false)
        };
    }

    public static async Task<TOut> MatchAsync<TOut>(this Result result,
        Func<Task<TOut>> onSuccess, Func<IReadOnlyList<Error>, Task<TOut>> onFailure) {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return result.Value switch {
            Success => await onSuccess().ConfigureAwait(false),
            Error error => await onFailure([error]).ConfigureAwait(false),
            ErrorList errors => await onFailure(errors).ConfigureAwait(false),
            _ => await onFailure([Results.Uninitialized]).ConfigureAwait(false)
        };
    }

    public static async Task<Result<T>> TapAsync<T>(this Result<T> result, Func<T, Task> action,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Value switch {
            Success<T> success => await CaptureAsync(async () => {
                await action(success.Value).ConfigureAwait(false);
                return result;
            }, static error => error, cancellationToken).ConfigureAwait(false),
            Error or ErrorList => result,
            _ => Results.Uninitialized
        };
    }

    public static async Task<Result> TapAsync(this Result result, Func<Task> action,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Value switch {
            Success => await CaptureAsync(async () => {
                await action().ConfigureAwait(false);
                return result;
            }, static error => error, cancellationToken).ConfigureAwait(false),
            Error or ErrorList => result,
            _ => Results.Uninitialized
        };
    }

    public static async Task<Result<T>> EnsureAsync<T>(this Result<T> result,
        Func<T, Task<bool>> predicate, Error error) {
        ArgumentNullException.ThrowIfNull(predicate);
        return result.Value switch {
            Success<T> success => await CaptureAsync<Result<T>>(async () =>
                await predicate(success.Value).ConfigureAwait(false) ? result : error ?? Results.MissingError,
                static failure => failure, default).ConfigureAwait(false),
            Error or ErrorList => result,
            _ => Results.Uninitialized
        };
    }

    public static async Task<Result> EnsureAsync(this Result result,
        Func<Task<bool>> predicate, Error error) {
        ArgumentNullException.ThrowIfNull(predicate);
        return result.Value switch {
            Success => await CaptureAsync<Result>(async () =>
                await predicate().ConfigureAwait(false) ? result : error ?? Results.MissingError,
                static failure => failure, default).ConfigureAwait(false),
            Error or ErrorList => result,
            _ => Results.Uninitialized
        };
    }

    /// <summary>Transforms errors asynchronously while preserving their order.</summary>
    /// <exception cref="ArgumentException">Mapped errors in a list have different categories.</exception>
    public static async Task<Result<T>> MapErrorAsync<T>(this Result<T> result,
        Func<Error, Task<Error>> map) {
        ArgumentNullException.ThrowIfNull(map);
        if (result.Value is ErrorList errors) {
            var mapped = await MapErrorsAsync(errors, map).ConfigureAwait(false);
            if (mapped.Failure is not null) return mapped.Failure;
            return new ErrorList(mapped.Errors!);
        }
        return result.Value switch {
            Success<T> => result,
            Error error => await CaptureAsync(async () => await map(error).ConfigureAwait(false) ?? Results.MissingError,
                static failure => failure, default).ConfigureAwait(false),
            _ => Results.Uninitialized
        };
    }

    /// <inheritdoc cref="MapErrorAsync{T}(Result{T}, Func{Error, Task{Error}})"/>
    public static async Task<Result> MapErrorAsync(this Result result,
        Func<Error, Task<Error>> map) {
        ArgumentNullException.ThrowIfNull(map);
        if (result.Value is ErrorList errors) {
            var mapped = await MapErrorsAsync(errors, map).ConfigureAwait(false);
            if (mapped.Failure is not null) return mapped.Failure;
            return new ErrorList(mapped.Errors!);
        }
        return result.Value switch {
            Success => result,
            Error error => await CaptureAsync(async () => await map(error).ConfigureAwait(false) ?? Results.MissingError,
                static failure => failure, default).ConfigureAwait(false),
            _ => Results.Uninitialized
        };
    }

    private static Task<(Error[]? Errors, Error? Failure)> MapErrorsAsync(ErrorList errors, Func<Error, Task<Error>> map)
        => CaptureAsync<(Error[]?, Error?)>(async () =>
            (await Task.WhenAll(errors.Select(async error => await map(error).ConfigureAwait(false))).ConfigureAwait(false), null),
            static failure => (null, failure), default);
}
