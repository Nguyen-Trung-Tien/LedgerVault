namespace LedgerVault.Application.Common;

public sealed record Result<T>
{
    public bool IsSuccess { get; init; }
    public T? Value { get; init; }
    public AppError? Error { get; init; }

    public static Result<T> Ok(T value) => new() { IsSuccess = true, Value = value };

    public static Result<T> Fail(AppError error) => new() { IsSuccess = false, Error = error };

    public static Result<T> Fail(
        string code,
        string i18nKey,
        IReadOnlyDictionary<string, string>? details = null,
        bool isRetryable = false) =>
        Fail(new AppError(code, i18nKey, details, isRetryable));
}
