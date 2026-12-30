using System.Diagnostics.CodeAnalysis;

namespace TransactionProcessing.UnionResults;

public static class ResultExtensions
{
    public static bool IsSuccess(this Result result) => result.Value is Success;

    public static bool IsSuccess<T>(this Result<T> result) => result.Value is Success<T>;

    public static bool IsFailure(this Result result) => !result.IsSuccess();

    public static bool IsFailure<T>(this Result<T> result) => !result.IsSuccess();

    /// <summary>Returns true for a success, including a success with a null payload.</summary>
    public static bool TryGetValue<T>(this Result<T> result, [MaybeNullWhen(false)] out T value)
    {
        if (result.Value is Success<T> success)
        {
            value = success.Value;
            return true;
        }

        value = default;
        return false;
    }

    public static IReadOnlyList<Error> GetErrors(this Result result) => ExtractErrors(result.Value);

    public static IReadOnlyList<Error> GetErrors<T>(this Result<T> result) => ExtractErrors(result.Value);

    public static string? GetErrorMessage(this Result result) => FormatErrors(result.GetErrors());

    public static string? GetErrorMessage<T>(this Result<T> result) => FormatErrors(result.GetErrors());

    private static IReadOnlyList<Error> ExtractErrors(object? value) => value switch
    {
        Error error => [error],
        ErrorList errors => errors,
        null => [Results.Uninitialized],
        _ => []
    };

    private static string? FormatErrors(IReadOnlyList<Error> errors)
        => errors.Count == 0 ? null : string.Join("; ", errors.Select(e => e.Message));
}
