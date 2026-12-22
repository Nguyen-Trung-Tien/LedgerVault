using System.Security.Cryptography;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public interface ISqliteConnectionFactory
{
    SemaphoreSlim WriteGate { get; }
    Task<Result<SqliteConnection>> OpenVaultConnectionAsync(string vaultId, CancellationToken ct = default);
}

public sealed class SqliteConnectionFactory(
    IAppPaths appPaths,
    IKeyStore keyStore,
    ILogger<SqliteConnectionFactory> logger) : ISqliteConnectionFactory, IDisposable
{
    private static int _batteriesInitialized;

    public SemaphoreSlim WriteGate { get; } = new(1, 1);

    public async Task<Result<SqliteConnection>> OpenVaultConnectionAsync(string vaultId, CancellationToken ct = default)
    {
        EnsureSqlCipherInitialized();

        var keyResult = await keyStore.GetOrCreateVaultKeyAsync(vaultId, ct).ConfigureAwait(false);
        if (!keyResult.IsSuccess || keyResult.Value is null)
        {
            return Result<SqliteConnection>.Fail(
                keyResult.Error ?? new AppError(ErrorCodes.CryptoKeyUnavailable, ErrorI18nKeys.CryptoKeyUnavailable));
        }

        var keyBytes = keyResult.Value;
        var dbPath = appPaths.GetVaultDatabasePath(vaultId);
        Directory.CreateDirectory(appPaths.GetVaultDirectory(vaultId));

        SqliteConnection? connection = null;
        try
        {
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private,
                Pooling = false
            };

            connection = new SqliteConnection(builder.ConnectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);

            // 1. SQLCipher key & cryptographic parameters MUST execute first.
            var hexKey = Convert.ToHexString(keyBytes);
            await ExecuteNonQueryAsync(connection, $"PRAGMA key = \"x'{hexKey}'\";", ct).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, "PRAGMA kdf_iter = 256000;", ct).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, "PRAGMA cipher_hmac_algorithm = HMAC_SHA512;", ct).ConfigureAwait(false);

            // 2. Durability, concurrency & referential integrity.
            await ExecuteNonQueryAsync(connection, "PRAGMA journal_mode = WAL;", ct).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, "PRAGMA synchronous = NORMAL;", ct).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, "PRAGMA foreign_keys = ON;", ct).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, "PRAGMA busy_timeout = 5000;", ct).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, "PRAGMA temp_store = MEMORY;", ct).ConfigureAwait(false);

            return Result<SqliteConnection>.Ok(connection);
        }
        catch (OperationCanceledException)
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }
        catch (SqliteException ex)
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            logger.LogError(ex, "SQLite/SQLCipher error opening vault {VaultId} (code {ErrorCode}).", vaultId, ex.SqliteErrorCode);
            var appError = ex.SqliteErrorCode switch
            {
                5 => new AppError(ErrorCodes.DbBusy, ErrorI18nKeys.DbBusy, IsRetryable: true),
                26 => new AppError(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed),
                11 => new AppError(ErrorCodes.DbCorrupt, ErrorI18nKeys.DbCorrupt),
                _ => new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected)
            };
            return Result<SqliteConnection>.Fail(appError);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    public static void EnsureSqlCipherInitialized()
    {
        if (Interlocked.Exchange(ref _batteriesInitialized, 1) == 0)
        {
            SQLitePCL.Batteries_V2.Init();
        }
    }

    public void Dispose() => WriteGate.Dispose();

    private static async Task ExecuteNonQueryAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
