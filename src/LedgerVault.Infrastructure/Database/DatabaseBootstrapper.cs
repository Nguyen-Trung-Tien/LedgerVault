using System.Collections.Concurrent;
using System.Text;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Models;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class DatabaseBootstrapper(
    IAppPaths appPaths,
    ISettingsService settingsService,
    ICorrelationContext correlationContext,
    ISqliteConnectionFactory connectionFactory,
    IMigrationRunner migrationRunner,
    ISeedRunner seedRunner,
    IAuditLogService auditLogService,
    ILogger<DatabaseBootstrapper> logger) : IDatabaseBootstrapper
{
    private static readonly byte[] PlaintextSqliteHeader = Encoding.ASCII.GetBytes("SQLite format 3\0");
    private readonly ConcurrentDictionary<string, StartupDiagnostics> _bootstrappedCache = new(StringComparer.OrdinalIgnoreCase);

    public void InvalidateCache(string vaultId)
    {
        if (!string.IsNullOrWhiteSpace(vaultId))
        {
            _bootstrappedCache.TryRemove(vaultId, out _);
        }
    }

    public async Task<Result<StartupDiagnostics>> BootstrapAsync(string vaultId, CancellationToken ct = default)
    {
        var cachedDbPath = appPaths.GetVaultDatabasePath(vaultId);
        if (_bootstrappedCache.TryGetValue(vaultId, out var cached) && File.Exists(cachedDbPath))
        {
            return Result<StartupDiagnostics>.Ok(cached);
        }

        var settingsResult = await settingsService.LoadAsync(ct).ConfigureAwait(false);
        if (!settingsResult.IsSuccess)
        {
            return Result<StartupDiagnostics>.Fail(
                settingsResult.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        var migrationResult = await migrationRunner.RunPendingMigrationsAsync(vaultId, ct).ConfigureAwait(false);
        if (!migrationResult.IsSuccess || migrationResult.Value is null)
        {
            return Result<StartupDiagnostics>.Fail(
                migrationResult.Error ?? new AppError(ErrorCodes.DbMigrationFailed, ErrorI18nKeys.DbMigrationFailed));
        }

        var seedResult = await seedRunner.RunSeedAsync(vaultId, ct).ConfigureAwait(false);
        if (!seedResult.IsSuccess || seedResult.Value is null)
        {
            return Result<StartupDiagnostics>.Fail(
                seedResult.Error ?? new AppError(ErrorCodes.DbConstraintViolation, ErrorI18nKeys.DbConstraintViolation));
        }

        if (migrationResult.Value.AppliedCount > 0)
        {
            await auditLogService.AppendAsync(
                vaultId,
                "DB_MIGRATED",
                "SCHEMA",
                migrationResult.Value.CurrentVersion.ToString(),
                null,
                ct).ConfigureAwait(false);
        }

        var journalMode = "unknown";
        var auditCount = 0;
        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (connResult.IsSuccess && connResult.Value is not null)
        {
            await using var conn = connResult.Value;
            await using (var modeCmd = conn.CreateCommand())
            {
                modeCmd.CommandText = "PRAGMA journal_mode;";
                journalMode = Convert.ToString(await modeCmd.ExecuteScalarAsync(ct).ConfigureAwait(false)) ?? "unknown";
            }

            await using (var countCmd = conn.CreateCommand())
            {
                countCmd.CommandText = "SELECT COUNT(*) FROM audit_logs;";
                auditCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
            }
        }

        var dbPath = appPaths.GetVaultDatabasePath(vaultId);
        var dbSize = File.Exists(dbPath) ? new FileInfo(dbPath).Length : 0L;
        var isEncrypted = IsDatabaseEncrypted(dbPath);

        var diagnostics = new StartupDiagnostics(
            VaultId: vaultId,
            DatabasePath: dbPath,
            LogsDirectory: appPaths.LogsDirectory,
            ConfigPath: appPaths.SettingsFilePath,
            CorrelationId: correlationContext.CorrelationId,
            IsSqlCipherEncrypted: isEncrypted,
            JournalMode: journalMode,
            SchemaVersion: migrationResult.Value.CurrentVersion,
            AppliedMigrationsCount: migrationResult.Value.AppliedCount,
            SeededCategoriesCount: seedResult.Value.CategoriesCount,
            SeededScenariosCount: seedResult.Value.ScenariosCount,
            AuditLogCount: auditCount,
            DatabaseSizeBytes: dbSize,
            LastBackupPath: migrationResult.Value.BackupPath,
            SettingsRecoveredFromCorruption: settingsService.WasRecoveredFromCorruption,
            CheckedAtUtc: DateTimeOffset.UtcNow);

        logger.LogInformation(
            "Bootstrap complete for vault {VaultId}: encrypted={Encrypted}, journalMode={JournalMode}, schemaVersion={SchemaVersion}, categories={Categories}.",
            vaultId, isEncrypted, journalMode, diagnostics.SchemaVersion, diagnostics.SeededCategoriesCount);

        _bootstrappedCache[vaultId] = diagnostics;
        return Result<StartupDiagnostics>.Ok(diagnostics);
    }

    public async Task<Result<string>> RunIntegrityCheckAsync(string vaultId, CancellationToken ct = default)
    {
        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<string>.Fail(
                connResult.Error ?? new AppError(ErrorCodes.DbCorrupt, ErrorI18nKeys.DbCorrupt));
        }

        await using var conn = connResult.Value;
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";
        var check = Convert.ToString(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false)) ?? "unknown";
        return Result<string>.Ok(check);
    }

    public static bool IsDatabaseEncrypted(string dbPath)
    {
        if (!File.Exists(dbPath))
        {
            return false;
        }

        Span<byte> header = stackalloc byte[16];
        using var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var read = fs.Read(header);
        if (read < 16)
        {
            return false;
        }

        return !header.SequenceEqual(PlaintextSqliteHeader);
    }
}
