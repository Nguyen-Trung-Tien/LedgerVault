using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class MigrationRunner(
    ISqliteConnectionFactory connectionFactory,
    IAppPaths appPaths,
    ILogger<MigrationRunner> logger) : IMigrationRunner
{
    private const string ResourcePrefix = "LedgerVault.Infrastructure.Migrations.";
    private const int MaxBackupsToKeep = 5;

    public async Task<Result<MigrationResult>> RunPendingMigrationsAsync(string vaultId, CancellationToken ct = default)
    {
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<MigrationResult>.Fail(
                    connResult.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var connection = connResult.Value;

            await EnsureSchemaMigrationsTableAsync(connection, ct).ConfigureAwait(false);
            var applied = await LoadAppliedMigrationsAsync(connection, ct).ConfigureAwait(false);
            var available = LoadEmbeddedMigrations();

            // Verify checksums for already-applied append-only migrations.
            foreach (var migration in available)
            {
                if (applied.TryGetValue(migration.Version, out var existingChecksum) &&
                    !string.Equals(existingChecksum, migration.ChecksumSha256, StringComparison.OrdinalIgnoreCase))
                {
                    logger.LogError("Migration checksum mismatch for v{Version} ({Name}).", migration.Version, migration.Name);
                    return Result<MigrationResult>.Fail(ErrorCodes.DbMigrationFailed, ErrorI18nKeys.DbMigrationFailed);
                }
            }

            var pending = available.Where(m => !applied.ContainsKey(m.Version)).OrderBy(m => m.Version).ToList();
            if (pending.Count == 0)
            {
                var currentVersion = applied.Count == 0 ? 0 : applied.Keys.Max();
                return Result<MigrationResult>.Ok(new MigrationResult(currentVersion, 0, GetLatestBackupPath(vaultId)));
            }

            string? backupPath = null;
            var currentVerBefore = applied.Count == 0 ? 0 : applied.Keys.Max();
            var dbPath = appPaths.GetVaultDatabasePath(vaultId);
            if (currentVerBefore > 0 && File.Exists(dbPath) && new FileInfo(dbPath).Length > 0)
            {
                backupPath = await CreatePreMigrationBackupAsync(connection, vaultId, currentVerBefore, ct).ConfigureAwait(false);
            }

            var appliedCount = 0;
            foreach (var migration in pending)
            {
                await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
                try
                {
                    await using (var cmd = connection.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = migration.Sql;
                        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    await using (var recordCmd = connection.CreateCommand())
                    {
                        recordCmd.Transaction = tx;
                        recordCmd.CommandText = """
                            INSERT INTO schema_migrations (version, name, applied_at, checksum_sha256)
                            VALUES (@version, @name, @applied_at, @checksum_sha256);
                            """;
                        recordCmd.Parameters.AddWithValue("@version", migration.Version);
                        recordCmd.Parameters.AddWithValue("@name", migration.Name);
                        recordCmd.Parameters.AddWithValue("@applied_at", DateTimeOffset.UtcNow.ToString("O"));
                        recordCmd.Parameters.AddWithValue("@checksum_sha256", migration.ChecksumSha256);
                        await recordCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    await tx.CommitAsync(ct).ConfigureAwait(false);
                    appliedCount++;
                    logger.LogInformation("Applied migration v{Version}: {Name} (vault {VaultId}).", migration.Version, migration.Name, vaultId);
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    logger.LogError(ex, "Failed migration v{Version}: {Name}. Transaction rolled back.", migration.Version, migration.Name);
                    return Result<MigrationResult>.Fail(ErrorCodes.DbMigrationFailed, ErrorI18nKeys.DbMigrationFailed);
                }
            }

            var latestVersion = pending.Max(m => m.Version);
            return Result<MigrationResult>.Ok(new MigrationResult(latestVersion, appliedCount, backupPath ?? GetLatestBackupPath(vaultId)));
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    private async Task<string> CreatePreMigrationBackupAsync(
        SqliteConnection connection,
        string vaultId,
        int currentVersion,
        CancellationToken ct)
    {
        var backupsDir = appPaths.GetVaultBackupsDirectory(vaultId);
        Directory.CreateDirectory(backupsDir);

        var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
        var backupFile = Path.Combine(backupsDir, $"pre_migration_v{currentVersion}_{timestamp}.db");
        var escapedPath = backupFile.Replace("'", "''", StringComparison.Ordinal);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"VACUUM INTO '{escapedPath}';";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        PruneOldBackups(backupsDir);
        logger.LogInformation("Created pre-migration backup at {BackupFile}.", backupFile);
        return backupFile;
    }

    private string? GetLatestBackupPath(string vaultId)
    {
        var backupsDir = appPaths.GetVaultBackupsDirectory(vaultId);
        if (!Directory.Exists(backupsDir))
        {
            return null;
        }

        return Directory.EnumerateFiles(backupsDir, "pre_migration_*.db")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static void PruneOldBackups(string backupsDir)
    {
        var files = Directory.EnumerateFiles(backupsDir, "pre_migration_*.db")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Skip(MaxBackupsToKeep)
            .ToList();

        foreach (var file in files)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Ignore transient lock on old snapshot during pruning.
            }
        }
    }

    private static async Task EnsureSchemaMigrationsTableAsync(SqliteConnection connection, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version INTEGER PRIMARY KEY NOT NULL,
                name TEXT NOT NULL,
                applied_at TEXT NOT NULL,
                checksum_sha256 TEXT NOT NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<Dictionary<int, string>> LoadAppliedMigrationsAsync(SqliteConnection connection, CancellationToken ct)
    {
        var result = new Dictionary<int, string>();
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT version, checksum_sha256 FROM schema_migrations ORDER BY version ASC;";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result[reader.GetInt32(0)] = reader.GetString(1);
        }

        return result;
    }

    private static List<MigrationScript> LoadEmbeddedMigrations()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var scripts = new List<MigrationScript>();

        foreach (var resourceName in assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal))
        {
            var fileName = resourceName[ResourcePrefix.Length..];
            var underscore = fileName.IndexOf('_');
            if (underscore <= 0 || !int.TryParse(fileName[..underscore], out var version))
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded migration resource: {resourceName}");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var sql = reader.ReadToEnd();
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql.ReplaceLineEndings("\n"))));

            scripts.Add(new MigrationScript(version, fileName, sql, hash));
        }

        return scripts;
    }

    private sealed record MigrationScript(int Version, string Name, string Sql, string ChecksumSha256);
}
