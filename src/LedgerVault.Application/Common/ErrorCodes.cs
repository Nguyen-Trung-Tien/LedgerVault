namespace LedgerVault.Application.Common;

public static class ErrorCodes
{
    // IO
    public const string IoFileNotFound = "IO_FILE_NOT_FOUND";
    public const string IoFileLocked = "IO_FILE_LOCKED";
    public const string IoDiskFull = "IO_DISK_FULL";
    public const string IoPathTraversal = "IO_PATH_TRAVERSAL";
    public const string IoFileTooLarge = "IO_FILE_TOO_LARGE";
    public const string IoImageDecodeFailed = "IO_IMAGE_DECODE_FAILED";

    // OS_PERM
    public const string OsPermDenied = "OS_PERM_DENIED";
    public const string OsPermHelloUnavailable = "OS_PERM_HELLO_UNAVAILABLE";

    // DB
    public const string DbBusy = "DB_BUSY";
    public const string DbCorrupt = "DB_CORRUPT";
    public const string DbMigrationFailed = "DB_MIGRATION_FAILED";
    public const string DbConstraintViolation = "DB_CONSTRAINT_VIOLATION";

    // VALIDATION
    public const string ValidationRequired = "VALIDATION_REQUIRED";
    public const string ValidationInvalidAmount = "VALIDATION_INVALID_AMOUNT";
    public const string ValidationInvalidDate = "VALIDATION_INVALID_DATE";
    public const string ValidationCurrencyMismatch = "VALIDATION_CURRENCY_MISMATCH";

    // LEDGER
    public const string LedgerUnbalanced = "LEDGER_UNBALANCED";
    public const string LedgerReconciledLocked = "LEDGER_RECONCILED_LOCKED";
    public const string LedgerAccountHasEntries = "LEDGER_ACCOUNT_HAS_ENTRIES";
    public const string LedgerAccountNonZeroBalance = "LEDGER_ACCOUNT_NON_ZERO_BALANCE";
    public const string LedgerAccountArchived = "LEDGER_ACCOUNT_ARCHIVED";
    public const string LedgerSystemEntryLocked = "LEDGER_SYSTEM_ENTRY_LOCKED";
    public const string LedgerAlreadyReversed = "LEDGER_ALREADY_REVERSED";
    public const string SavingsAlreadySettled = "SAVINGS_ALREADY_SETTLED";

    // IMPORT
    public const string ImportSchemaInvalid = "IMPORT_SCHEMA_INVALID";
    public const string ImportEmptyFile = "IMPORT_EMPTY_FILE";
    public const string ImportRegexTimeout = "IMPORT_REGEX_TIMEOUT";

    // CRYPTO
    public const string CryptoKeyUnavailable = "CRYPTO_KEY_UNAVAILABLE";
    public const string CryptoDecryptFailed = "CRYPTO_DECRYPT_FAILED";
    public const string CryptoInvalidRecoveryKey = "CRYPTO_INVALID_RECOVERY_KEY";
    public const string CryptoInvalidPin = "CRYPTO_INVALID_PIN";
    public const string CryptoLockedOut = "CRYPTO_LOCKED_OUT";

    // CONFLICT
    public const string ConflictOptimisticLock = "CONFLICT_OPTIMISTIC_LOCK";
    public const string ConflictDuplicateName = "CONFLICT_DUPLICATE_NAME";

    // INTERNAL
    public const string InternalUnexpected = "INTERNAL_UNEXPECTED";
}

public static class ErrorI18nKeys
{
    public const string IoFileNotFound = "Error.IO.FileNotFound";
    public const string IoFileLocked = "Error.IO.FileLocked";
    public const string IoDiskFull = "Error.IO.DiskFull";
    public const string IoPathTraversal = "Error.IO.PathTraversal";
    public const string IoFileTooLarge = "Error.IO.FileTooLarge";
    public const string IoImageDecodeFailed = "Error.IO.ImageDecodeFailed";

    public const string OsPermDenied = "Error.OsPerm.Denied";
    public const string OsPermHelloUnavailable = "Error.OsPerm.HelloUnavailable";

    public const string DbBusy = "Error.Db.Busy";
    public const string DbCorrupt = "Error.Db.Corrupt";
    public const string DbMigrationFailed = "Error.Db.MigrationFailed";
    public const string DbConstraintViolation = "Error.Db.Constraint";

    public const string ValidationRequired = "Error.Validation.Required";
    public const string ValidationInvalidAmount = "Error.Validation.InvalidAmount";
    public const string ValidationInvalidDate = "Error.Validation.InvalidDate";
    public const string ValidationCurrencyMismatch = "Error.Validation.CurrencyMismatch";

    public const string LedgerUnbalanced = "Error.Ledger.Unbalanced";
    public const string LedgerReconciledLocked = "Error.Ledger.ReconciledLocked";
    public const string LedgerAccountHasEntries = "Error.Ledger.AccountHasEntries";
    public const string LedgerAccountNonZeroBalance = "Error.Ledger.AccountNonZeroBalance";
    public const string LedgerAccountArchived = "Error.Ledger.AccountArchived";
    public const string LedgerSystemEntryLocked = "Error.Ledger.SystemEntryLocked";
    public const string LedgerAlreadyReversed = "Error.Ledger.AlreadyReversed";
    public const string SavingsAlreadySettled = "Error.Savings.AlreadySettled";

    public const string ImportSchemaInvalid = "Error.Import.SchemaInvalid";
    public const string ImportEmptyFile = "Error.Import.EmptyFile";
    public const string ImportRegexTimeout = "Error.Import.RegexTimeout";

    public const string CryptoKeyUnavailable = "Error.Crypto.KeyUnavailable";
    public const string CryptoDecryptFailed = "Error.Crypto.DecryptFailed";
    public const string CryptoInvalidRecoveryKey = "Error.Crypto.InvalidRecoveryKey";
    public const string CryptoInvalidPin = "Error.Crypto.InvalidPin";
    public const string CryptoLockedOut = "Error.Crypto.LockedOut";

    public const string ConflictOptimisticLock = "Error.Conflict.OptimisticLock";
    public const string ConflictDuplicateName = "Error.Conflict.DuplicateName";

    public const string InternalUnexpected = "Error.Internal.Unexpected";
}
