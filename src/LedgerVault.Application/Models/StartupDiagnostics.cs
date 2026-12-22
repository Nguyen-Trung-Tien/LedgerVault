namespace LedgerVault.Application.Models;

public sealed record StartupDiagnostics(
    string VaultId,
    string DatabasePath,
    string LogsDirectory,
    string ConfigPath,
    string CorrelationId,
    bool IsSqlCipherEncrypted,
    string JournalMode,
    int SchemaVersion,
    int AppliedMigrationsCount,
    int SeededCategoriesCount,
    int SeededScenariosCount,
    int AuditLogCount,
    long DatabaseSizeBytes,
    string? LastBackupPath,
    bool SettingsRecoveredFromCorruption,
    DateTimeOffset CheckedAtUtc);

public sealed record MigrationResult(
    int CurrentVersion,
    int AppliedCount,
    string? BackupPath);

public sealed record SeedResult(
    int VaultCount,
    int CategoriesCount,
    int ScenariosCount);
