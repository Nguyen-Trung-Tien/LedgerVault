namespace LedgerVault.Application.Common;

public readonly record struct AppError(
    string Code,
    string I18nKey,
    IReadOnlyDictionary<string, string>? Details = null,
    bool IsRetryable = false);

public readonly record struct Unit
{
    public static readonly Unit Value = default;
}
