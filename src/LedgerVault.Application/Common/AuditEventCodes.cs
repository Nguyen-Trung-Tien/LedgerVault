namespace LedgerVault.Application.Common;

public static class AuditEventCodes
{
    public const string VaultCreated = "VAULT_CREATED";
    public const string VaultOpened = "VAULT_OPENED";
    public const string VaultLocked = "VAULT_LOCKED";
    public const string PinChanged = "PIN_CHANGED";
    public const string PinRemoved = "PIN_REMOVED";
    public const string RecoveryKeyGenerated = "RECOVERY_KEY_GENERATED";
    public const string RecoveryKeyRotated = "RECOVERY_KEY_ROTATED";
    public const string BackupCreated = "BACKUP_CREATED";
    public const string BackupRestored = "BACKUP_RESTORED";
    public const string ReconcileLock = "RECONCILE_LOCK";
    public const string ReconcileUnlock = "RECONCILE_UNLOCK";
    public const string EntryPosted = "ENTRY_POSTED";
    public const string EntryUpdated = "ENTRY_UPDATED";
    public const string EntryReversal = "ENTRY_REVERSAL";
    public const string EntryVoid = "ENTRY_VOID";
    public const string ImportCompleted = "IMPORT_COMPLETED";
    public const string AccountCreated = "ACCOUNT_CREATED";
    public const string AccountUpdated = "ACCOUNT_UPDATED";
    public const string AccountArchived = "ACCOUNT_ARCHIVED";
}
