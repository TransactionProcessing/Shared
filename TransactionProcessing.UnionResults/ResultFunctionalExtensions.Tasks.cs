namespace TransactionProcessing.UnionResults;

public static partial class ResultFunctionalExtensions {
    // TASK-BASED CHAINING: allows awaitable pipelines without awaiting at every step.
    public static async Task<Result<TOut>> Map<TIn, TOut>(this Task<Result<TIn>> result,
        Func<TIn, TOut> map, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Map(map);

    public static async Task<Result<TOut>> Bind<TIn, TOut>(this Task<Result<TIn>> result,
        Func<TIn, Result<TOut>> bind, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Bind(bind);

    public static async Task<Result> Bind<TIn>(this Task<Result<TIn>> result,
        Func<TIn, Result> bind, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Bind(bind);

    public static async Task<Result<TOut>> Bind<TOut>(this Task<Result> result,
        Func<Result<TOut>> bind, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Bind(bind);

    public static async Task<Result> Bind(this Task<Result> result,
        Func<Result> bind, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Bind(bind);

    public static async Task<TOut> Match<TIn, TOut>(this Task<Result<TIn>> result,
        Func<TIn, TOut> onSuccess, Func<IReadOnlyList<Error>, TOut> onFailure, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Match(onSuccess, onFailure);

    public static async Task<TOut> Match<TOut>(this Task<Result> result,
        Func<TOut> onSuccess, Func<IReadOnlyList<Error>, TOut> onFailure, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Match(onSuccess, onFailure);

    public static async Task<Result<T>> Tap<T>(this Task<Result<T>> result,
        Action<T> action, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Tap(action);

    public static async Task<Result> Tap(this Task<Result> result,
        Action action, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Tap(action);

    public static async Task<Result<T>> Ensure<T>(this Task<Result<T>> result,
        Func<T, bool> predicate, Error error, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Ensure(predicate, error);

    public static async Task<Result> Ensure(this Task<Result> result,
        Func<bool> predicate, Error error, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).Ensure(predicate, error);

    public static async Task<Result<T>> MapError<T>(this Task<Result<T>> result,
        Func<Error, Error> map, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).MapError(map);

    public static async Task<Result> MapError(this Task<Result> result,
        Func<Error, Error> map, CancellationToken cancellationToken = default)
        => (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).MapError(map);

    public static async Task<Result<TOut>> MapAsync<TIn, TOut>(this Task<Result<TIn>> result,
        Func<TIn, Task<TOut>> map, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).MapAsync(map, cancellationToken).ConfigureAwait(false);

    public static async Task<Result<TOut>> BindAsync<TIn, TOut>(this Task<Result<TIn>> result,
        Func<TIn, Task<Result<TOut>>> bind, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).BindAsync(bind, cancellationToken).ConfigureAwait(false);

    public static async Task<Result> BindAsync<TIn>(this Task<Result<TIn>> result,
        Func<TIn, Task<Result>> bind, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).BindAsync(bind, cancellationToken).ConfigureAwait(false);

    public static async Task<Result<TOut>> BindAsync<TOut>(this Task<Result> result,
        Func<Task<Result<TOut>>> bind, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).BindAsync(bind, cancellationToken).ConfigureAwait(false);

    public static async Task<Result> BindAsync(this Task<Result> result,
        Func<Task<Result>> bind, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).BindAsync(bind, cancellationToken).ConfigureAwait(false);

    public static async Task<TOut> MatchAsync<TIn, TOut>(this Task<Result<TIn>> result,
        Func<TIn, Task<TOut>> onSuccess, Func<IReadOnlyList<Error>, Task<TOut>> onFailure, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).MatchAsync(onSuccess, onFailure).ConfigureAwait(false);

    public static async Task<TOut> MatchAsync<TOut>(this Task<Result> result,
        Func<Task<TOut>> onSuccess, Func<IReadOnlyList<Error>, Task<TOut>> onFailure, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).MatchAsync(onSuccess, onFailure).ConfigureAwait(false);

    public static async Task<Result<T>> TapAsync<T>(this Task<Result<T>> result,
        Func<T, Task> action, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).TapAsync(action, cancellationToken).ConfigureAwait(false);

    public static async Task<Result> TapAsync(this Task<Result> result,
        Func<Task> action, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).TapAsync(action, cancellationToken).ConfigureAwait(false);

    public static async Task<Result<T>> EnsureAsync<T>(this Task<Result<T>> result,
        Func<T, Task<bool>> predicate, Error error, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).EnsureAsync(predicate, error).ConfigureAwait(false);

    public static async Task<Result> EnsureAsync(this Task<Result> result,
        Func<Task<bool>> predicate, Error error, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).EnsureAsync(predicate, error).ConfigureAwait(false);

    public static async Task<Result<T>> MapErrorAsync<T>(this Task<Result<T>> result,
        Func<Error, Task<Error>> map, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).MapErrorAsync(map).ConfigureAwait(false);

    public static async Task<Result> MapErrorAsync(this Task<Result> result,
        Func<Error, Task<Error>> map, CancellationToken cancellationToken = default)
        => await (await WaitForInput(result, cancellationToken).ConfigureAwait(false)).MapErrorAsync(map).ConfigureAwait(false);

    public static Task<Result<TOut>> MapAsync<TIn, TOut>(this Task<Result<TIn>> result,
        Func<TIn, CancellationToken, Task<TOut>> map, CancellationToken cancellationToken) {
        ArgumentNullException.ThrowIfNull(map);
        return result.MapAsync(value => map(value, cancellationToken), cancellationToken);
    }

    public static Task<Result<TOut>> BindAsync<TIn, TOut>(this Task<Result<TIn>> result,
        Func<TIn, CancellationToken, Task<Result<TOut>>> bind, CancellationToken cancellationToken) {
        ArgumentNullException.ThrowIfNull(bind);
        return result.BindAsync(value => bind(value, cancellationToken), cancellationToken);
    }

    public static Task<Result<T>> TapAsync<T>(this Task<Result<T>> result,
        Func<T, CancellationToken, Task> action, CancellationToken cancellationToken) {
        ArgumentNullException.ThrowIfNull(action);
        return result.TapAsync(value => action(value, cancellationToken), cancellationToken);
    }

    public static Task<TOut> MatchAsync<TIn, TOut>(this Task<Result<TIn>> result,
        Func<TIn, CancellationToken, Task<TOut>> onSuccess,
        Func<IReadOnlyList<Error>, CancellationToken, Task<TOut>> onFailure, CancellationToken cancellationToken) {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return result.MatchAsync(value => onSuccess(value, cancellationToken),
            errors => onFailure(errors, cancellationToken), cancellationToken);
    }

    private static Task<T> WaitForInput<T>(Task<T> input, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        return input.WaitAsync(cancellationToken);
    }
}
