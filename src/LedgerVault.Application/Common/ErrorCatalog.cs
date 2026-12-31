namespace LedgerVault.Application.Common;

/// <summary>
/// Single source of truth mapping every ERROR_CODE to its exact i18n resource key.
/// Prevents callers from returning mismatched codes or hard-coded error text.
/// </summary>
public static class ErrorCatalog
{
    public static IReadOnlyDictionary<string, string> CodeToI18nKey { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // IO
            [ErrorCodes.IoFileNotFound] = ErrorI18nKeys.IoFileNotFound,
            [ErrorCodes.IoFileLocked] = ErrorI18nKeys.IoFileLocked,
            [ErrorCodes.IoDiskFull] = ErrorI18nKeys.IoDiskFull,
            [ErrorCodes.IoPathTraversal] = ErrorI18nKeys.IoPathTraversal,
            [ErrorCodes.IoFileTooLarge] = ErrorI18nKeys.IoFileTooLarge,
            [ErrorCodes.IoImageDecodeFailed] = ErrorI18nKeys.IoImageDecodeFailed,

            // OS_PERM
            [ErrorCodes.OsPermDenied] = ErrorI18nKeys.OsPermDenied,
            [ErrorCodes.OsPermHelloUnavailable] = ErrorI18nKeys.OsPermHelloUnavailable,

            // DB
            [ErrorCodes.DbBusy] = ErrorI18nKeys.DbBusy,
            [ErrorCodes.DbCorrupt] = ErrorI18nKeys.DbCorrupt,
            [ErrorCodes.DbMigrationFailed] = ErrorI18nKeys.DbMigrationFailed,
            [ErrorCodes.DbConstraintViolation] = ErrorI18nKeys.DbConstraintViolation,

            // VALIDATION
            [ErrorCodes.ValidationRequired] = ErrorI18nKeys.ValidationRequired,
            [ErrorCodes.ValidationInvalidAmount] = ErrorI18nKeys.ValidationInvalidAmount,
            [ErrorCodes.ValidationInvalidDate] = ErrorI18nKeys.ValidationInvalidDate,
            [ErrorCodes.ValidationCurrencyMismatch] = ErrorI18nKeys.ValidationCurrencyMismatch,

            // LEDGER
            [ErrorCodes.LedgerUnbalanced] = ErrorI18nKeys.LedgerUnbalanced,
            [ErrorCodes.LedgerReconciledLocked] = ErrorI18nKeys.LedgerReconciledLocked,
            [ErrorCodes.LedgerAccountHasEntries] = ErrorI18nKeys.LedgerAccountHasEntries,
            [ErrorCodes.LedgerAccountNonZeroBalance] = ErrorI18nKeys.LedgerAccountNonZeroBalance,
            [ErrorCodes.LedgerAccountArchived] = ErrorI18nKeys.LedgerAccountArchived,
            [ErrorCodes.LedgerSystemEntryLocked] = ErrorI18nKeys.LedgerSystemEntryLocked,
            [ErrorCodes.LedgerAlreadyReversed] = ErrorI18nKeys.LedgerAlreadyReversed,
            [ErrorCodes.SavingsAlreadySettled] = ErrorI18nKeys.SavingsAlreadySettled,

            // IMPORT
            [ErrorCodes.ImportSchemaInvalid] = ErrorI18nKeys.ImportSchemaInvalid,
            [ErrorCodes.ImportEmptyFile] = ErrorI18nKeys.ImportEmptyFile,
            [ErrorCodes.ImportRegexTimeout] = ErrorI18nKeys.ImportRegexTimeout,

            // CRYPTO
            [ErrorCodes.CryptoKeyUnavailable] = ErrorI18nKeys.CryptoKeyUnavailable,
            [ErrorCodes.CryptoDecryptFailed] = ErrorI18nKeys.CryptoDecryptFailed,
            [ErrorCodes.CryptoInvalidRecoveryKey] = ErrorI18nKeys.CryptoInvalidRecoveryKey,
            [ErrorCodes.CryptoInvalidPin] = ErrorI18nKeys.CryptoInvalidPin,
            [ErrorCodes.CryptoLockedOut] = ErrorI18nKeys.CryptoLockedOut,

            // CONFLICT
            [ErrorCodes.ConflictOptimisticLock] = ErrorI18nKeys.ConflictOptimisticLock,
            [ErrorCodes.ConflictDuplicateName] = ErrorI18nKeys.ConflictDuplicateName,

            // INTERNAL
            [ErrorCodes.InternalUnexpected] = ErrorI18nKeys.InternalUnexpected
        };

    public static AppError Create(
        string code,
        IReadOnlyDictionary<string, string>? details = null,
        bool isRetryable = false)
    {
        if (CodeToI18nKey.TryGetValue(code, out var i18nKey))
        {
            return new AppError(code, i18nKey, details, isRetryable);
        }

        return new AppError(
            ErrorCodes.InternalUnexpected,
            ErrorI18nKeys.InternalUnexpected,
            new Dictionary<string, string> { ["unknownCode"] = code },
            IsRetryable: false);
    }

    public static Result<T> Fail<T>(
        string code,
        IReadOnlyDictionary<string, string>? details = null,
        bool isRetryable = false) =>
        Result<T>.Fail(Create(code, details, isRetryable));

    public static Result<T> FailField<T>(string code, string fieldName, string? reason = null)
    {
        var details = new Dictionary<string, string> { ["field"] = fieldName };
        if (!string.IsNullOrWhiteSpace(reason))
        {
            details["reason"] = reason;
        }

        return Fail<T>(code, details);
    }

    public static bool IsKnownCode(string code) => CodeToI18nKey.ContainsKey(code);
}
