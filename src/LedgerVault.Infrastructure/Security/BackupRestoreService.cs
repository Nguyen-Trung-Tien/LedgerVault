using System.Globalization;
using System.Text;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Infrastructure.Database;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Security;

public sealed class BackupRestoreService(
    ISqliteConnectionFactory connectionFactory,
    IVaultCryptoService vaultCryptoService,
    IAppPaths appPaths,
    IAuditLogService auditLogService,
    ILogger<BackupRestoreService> logger) : IBackupRestoreService
{
    public async Task<Result<BackupResult>> CreateEncryptedBackupAsync(
        string vaultId,
        string destinationFilePath,
        string backupPassword,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destinationFilePath) || string.IsNullOrWhiteSpace(backupPassword) || backupPassword.Length < 8)
        {
            return Result<BackupResult>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        Directory.CreateDirectory(appPaths.TempDirectory);
        var tempPlainSnapshot = Path.Combine(appPaths.TempDirectory, $"backup_snap_{Guid.NewGuid():N}.db");

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<BackupResult>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using (var conn = connRes.Value)
            {
                var escaped = tempPlainSnapshot.Replace("'", "''", StringComparison.Ordinal);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"VACUUM INTO '{escaped}';";
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            var encRes = await vaultCryptoService.EncryptBackupFileAsync(
                tempPlainSnapshot,
                destinationFilePath,
                backupPassword,
                ct).ConfigureAwait(false);

            if (!encRes.IsSuccess)
            {
                return Result<BackupResult>.Fail(
                    encRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            var info = new FileInfo(destinationFilePath);
            var nowUtc = DateTimeOffset.UtcNow.ToString("O");
            await auditLogService.AppendAsync(vaultId, AuditEventCodes.BackupCreated, "vault", vaultId, null, ct).ConfigureAwait(false);

            return Result<BackupResult>.Ok(new BackupResult(destinationFilePath, info.Length, nowUtc));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to create encrypted backup for vault {VaultId}.", vaultId);
            return Result<BackupResult>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
            TryDeleteTempFile(tempPlainSnapshot);
        }
    }

    public async Task<Result<Unit>> RestoreEncryptedBackupAsync(
        string vaultId,
        string sourceBackupPath,
        string backupPassword,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourceBackupPath) || !File.Exists(sourceBackupPath) || string.IsNullOrWhiteSpace(backupPassword))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        Directory.CreateDirectory(appPaths.TempDirectory);
        var tempRestored = Path.Combine(appPaths.TempDirectory, $"restore_{Guid.NewGuid():N}.db");

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var decRes = await vaultCryptoService.DecryptBackupFileAsync(
                sourceBackupPath,
                tempRestored,
                backupPassword,
                ct).ConfigureAwait(false);

            if (!decRes.IsSuccess)
            {
                return Result<Unit>.Fail(
                    decRes.Error ?? new AppError(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed));
            }

            var dbPath = appPaths.GetVaultDatabasePath(vaultId);
            Directory.CreateDirectory(appPaths.GetVaultDirectory(vaultId));

            // Keep a safety backup of the current database before replacing
            if (File.Exists(dbPath))
            {
                var backupsDir = appPaths.GetVaultBackupsDirectory(vaultId);
                Directory.CreateDirectory(backupsDir);
                var preRestore = Path.Combine(backupsDir, $"pre_restore_{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.db");
                File.Copy(dbPath, preRestore, overwrite: true);
            }

            // Clear SQLite pools before replacing file
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Copy(tempRestored, dbPath, overwrite: true);
            TryDeleteTempFile(dbPath + "-wal");
            TryDeleteTempFile(dbPath + "-shm");

            await auditLogService.AppendAsync(vaultId, AuditEventCodes.BackupRestored, "vault", vaultId, null, ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to restore encrypted backup for vault {VaultId}.", vaultId);
            return Result<Unit>.Fail(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
            TryDeleteTempFile(tempRestored);
        }
    }

    public async Task<Result<string>> ExportLedgerCsvAsync(
        string vaultId,
        string destinationCsvPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destinationCsvPath))
        {
            return Result<string>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<string>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("EntryDate,EntryId,Status,Type,Description,Account,Category,Direction,AmountMinor,Currency,BaseAmountMinor,Memo");

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT je.entry_date, je.id, je.status, je.entry_type, je.description,
                       a.name, COALESCE(c.name, ''), jl.direction, jl.amount_minor, jl.currency, jl.base_amount_minor, COALESCE(jl.memo, '')
                FROM journal_lines jl
                INNER JOIN journal_entries je ON je.id = jl.entry_id
                INNER JOIN accounts a ON a.id = jl.account_id
                LEFT JOIN categories c ON c.id = jl.category_id
                ORDER BY je.entry_date DESC, je.id ASC;
                """;

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                sb.Append(CsvEscape(reader.GetString(0))).Append(',')
                  .Append(CsvEscape(reader.GetString(1))).Append(',')
                  .Append(CsvEscape(reader.GetString(2))).Append(',')
                  .Append(CsvEscape(reader.GetString(3))).Append(',')
                  .Append(CsvEscape(reader.GetString(4))).Append(',')
                  .Append(CsvEscape(reader.GetString(5))).Append(',')
                  .Append(CsvEscape(reader.GetString(6))).Append(',')
                  .Append(CsvEscape(reader.GetString(7))).Append(',')
                  .Append(reader.GetInt64(8).ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(CsvEscape(reader.GetString(9))).Append(',')
                  .Append(reader.GetInt64(10).ToString(CultureInfo.InvariantCulture)).Append(',')
                  .AppendLine(CsvEscape(reader.GetString(11)));
            }

            var parentDir = Path.GetDirectoryName(destinationCsvPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            // UTF-8 with BOM for seamless Vietnamese Excel display
            await File.WriteAllTextAsync(destinationCsvPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct).ConfigureAwait(false);
            return Result<string>.Ok(destinationCsvPath);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to export ledger CSV for vault {VaultId}.", vaultId);
            return Result<string>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    private static string CsvEscape(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore transient temp cleanup errors.
        }
    }
}
