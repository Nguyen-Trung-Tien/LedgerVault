using System.Security.Cryptography;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Infrastructure.Database;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Storage;

/// <summary>
/// AES-256-GCM encrypted Receipt Vault with strict <= 20 MB in-memory LRU cache.
/// </summary>
public sealed class ReceiptVaultService(
    ISqliteConnectionFactory connectionFactory,
    IKeyStore keyStore,
    IAppPaths appPaths,
    ISafePathValidator pathValidator,
    ILogger<ReceiptVaultService> logger) : IReceiptVaultService
{
    private const long MaxCacheBytes = 20L * 1024L * 1024L;
    private const long MaxReceiptSizeBytes = 15L * 1024L * 1024L;
    private static readonly string[] AllowedReceiptExts = [".png", ".jpg", ".jpeg", ".webp", ".pdf"];

    private readonly object _cacheLock = new();
    private readonly LinkedList<(string Key, byte[] Data)> _lruList = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, byte[] Data)>> _lruMap = new(StringComparer.Ordinal);
    private long _currentCacheBytes;

    public long CurrentCacheBytes
    {
        get { lock (_cacheLock) { return _currentCacheBytes; } }
    }

    public async Task<Result<IReadOnlyList<Receipt>>> ListReceiptsAsync(string vaultId, string? entryId = null, CancellationToken ct = default)
    {
        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<IReadOnlyList<Receipt>>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = string.IsNullOrWhiteSpace(entryId)
            ? "SELECT id, entry_id, relative_path, original_mime, original_size_bytes, stored_size_bytes, sha256, is_encrypted, created_at FROM receipts ORDER BY created_at DESC;"
            : "SELECT id, entry_id, relative_path, original_mime, original_size_bytes, stored_size_bytes, sha256, is_encrypted, created_at FROM receipts WHERE entry_id = @eid ORDER BY created_at DESC;";
        if (!string.IsNullOrWhiteSpace(entryId))
        {
            cmd.Parameters.AddWithValue("@eid", entryId);
        }

        var list = new List<Receipt>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new Receipt(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetInt64(4), r.GetInt64(5), r.GetString(6), r.GetInt32(7) == 1, r.GetString(8)));
        }

        return Result<IReadOnlyList<Receipt>>.Ok(list);
    }

    public async Task<Result<Receipt>> StoreReceiptAsync(
        string vaultId,
        string entryId,
        string sourceFilePath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            return Result<Receipt>.Fail(ErrorCodes.IoFileNotFound, ErrorI18nKeys.IoFileNotFound);
        }

        var ext = Path.GetExtension(sourceFilePath).ToLowerInvariant();
        if (!AllowedReceiptExts.Contains(ext))
        {
            return Result<Receipt>.Fail(ErrorCodes.IoImageDecodeFailed, ErrorI18nKeys.IoImageDecodeFailed);
        }

        var fileInfo = new FileInfo(sourceFilePath);
        if (fileInfo.Length > MaxReceiptSizeBytes)
        {
            return Result<Receipt>.Fail(ErrorCodes.IoFileTooLarge, ErrorI18nKeys.IoFileTooLarge);
        }

        var keyRes = await keyStore.GetOrCreateVaultKeyAsync(vaultId, ct).ConfigureAwait(false);
        if (!keyRes.IsSuccess || keyRes.Value is null)
        {
            return Result<Receipt>.Fail(
                keyRes.Error ?? new AppError(ErrorCodes.CryptoKeyUnavailable, ErrorI18nKeys.CryptoKeyUnavailable));
        }

        var plaintext = await File.ReadAllBytesAsync(sourceFilePath, ct).ConfigureAwait(false);
        var sha256 = Convert.ToHexString(SHA256.HashData(plaintext));
        var id = $"rcpt_{Guid.NewGuid():N}";
        var relPath = Path.Combine("receipts", $"{id}.lvrcpt");

        var vaultDir = appPaths.GetVaultDirectory(vaultId);
        var fullTarget = Path.Combine(vaultDir, relPath);
        var safeCheck = pathValidator.ValidateUnderRoot(fullTarget, vaultDir);
        if (!safeCheck.IsSuccess)
        {
            return Result<Receipt>.Fail(safeCheck.Error!.Value);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullTarget)!);

        // Encrypt with AES-256-GCM: [12-byte nonce][16-byte tag][ciphertext]
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var ciphertext = new byte[plaintext.Length];
        using (var aes = new AesGcm(keyRes.Value, 16))
        {
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
        }

        var package = new byte[12 + 16 + ciphertext.Length];
        Buffer.BlockCopy(nonce, 0, package, 0, 12);
        Buffer.BlockCopy(tag, 0, package, 12, 16);
        Buffer.BlockCopy(ciphertext, 0, package, 28, ciphertext.Length);

        await File.WriteAllBytesAsync(fullTarget, package, ct).ConfigureAwait(false);

        var mime = ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".pdf" => "application/pdf",
            _ => "image/jpeg"
        };
        var nowUtc = DateTimeOffset.UtcNow.ToString("O");

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Receipt>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO receipts (id, entry_id, relative_path, original_mime, original_size_bytes, stored_size_bytes, sha256, is_encrypted, created_at)
                VALUES (@id, @eid, @rel, @mime, @orig, @stored, @sha, 1, @now);
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@eid", entryId);
            cmd.Parameters.AddWithValue("@rel", relPath);
            cmd.Parameters.AddWithValue("@mime", mime);
            cmd.Parameters.AddWithValue("@orig", plaintext.LongLength);
            cmd.Parameters.AddWithValue("@stored", package.LongLength);
            cmd.Parameters.AddWithValue("@sha", sha256);
            cmd.Parameters.AddWithValue("@now", nowUtc);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<Receipt>.Ok(new Receipt(id, entryId, relPath, mime, plaintext.LongLength, package.LongLength, sha256, true, nowUtc));
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<byte[]>> DecryptReceiptBytesAsync(string vaultId, string receiptId, CancellationToken ct = default)
    {
        var cacheKey = $"{vaultId}:{receiptId}";
        lock (_cacheLock)
        {
            if (_lruMap.TryGetValue(cacheKey, out var node))
            {
                _lruList.Remove(node);
                _lruList.AddFirst(node);
                return Result<byte[]>.Ok(node.Value.Data);
            }
        }

        var listRes = await ListReceiptsAsync(vaultId, null, ct).ConfigureAwait(false);
        var rcpt = listRes.Value?.FirstOrDefault(r => string.Equals(r.Id, receiptId, StringComparison.Ordinal));
        if (rcpt is null)
        {
            return Result<byte[]>.Fail(ErrorCodes.IoFileNotFound, ErrorI18nKeys.IoFileNotFound);
        }

        var vaultDir = appPaths.GetVaultDirectory(vaultId);
        var fullPath = Path.Combine(vaultDir, rcpt.RelativePath);
        var safeCheck = pathValidator.ValidateUnderRoot(fullPath, vaultDir);
        if (!safeCheck.IsSuccess || !File.Exists(fullPath))
        {
            return Result<byte[]>.Fail(ErrorCodes.IoFileNotFound, ErrorI18nKeys.IoFileNotFound);
        }

        var keyRes = await keyStore.GetOrCreateVaultKeyAsync(vaultId, ct).ConfigureAwait(false);
        if (!keyRes.IsSuccess || keyRes.Value is null)
        {
            return Result<byte[]>.Fail(ErrorCodes.CryptoKeyUnavailable, ErrorI18nKeys.CryptoKeyUnavailable);
        }

        try
        {
            var package = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
            if (package.Length < 28)
            {
                return Result<byte[]>.Fail(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed);
            }

            var nonce = package.AsSpan(0, 12);
            var tag = package.AsSpan(12, 16);
            var cipher = package.AsSpan(28);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(keyRes.Value, 16))
            {
                aes.Decrypt(nonce, cipher, tag, plain);
            }

            PutInLruCache(cacheKey, plain);
            return Result<byte[]>.Ok(plain);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to decrypt receipt {ReceiptId}.", receiptId);
            return Result<byte[]>.Fail(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed);
        }
    }

    public async Task<Result<Unit>> DeleteReceiptAsync(string vaultId, string receiptId, CancellationToken ct = default)
    {
        var listRes = await ListReceiptsAsync(vaultId, null, ct).ConfigureAwait(false);
        var rcpt = listRes.Value?.FirstOrDefault(r => string.Equals(r.Id, receiptId, StringComparison.Ordinal));

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Unit>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM receipts WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", receiptId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }

        if (rcpt is not null)
        {
            var vaultDir = appPaths.GetVaultDirectory(vaultId);
            var fullPath = Path.Combine(vaultDir, rcpt.RelativePath);
            if (pathValidator.ValidateUnderRoot(fullPath, vaultDir).IsSuccess && File.Exists(fullPath))
            {
                try { File.Delete(fullPath); } catch { /* ignore */ }
            }
        }

        RemoveFromCache($"{vaultId}:{receiptId}");
        return Result<Unit>.Ok(Unit.Value);
    }

    public void ClearMemoryCache()
    {
        lock (_cacheLock)
        {
            _lruList.Clear();
            _lruMap.Clear();
            _currentCacheBytes = 0;
        }
    }

    private void PutInLruCache(string key, byte[] data)
    {
        if (data.LongLength > MaxCacheBytes)
        {
            return;
        }

        lock (_cacheLock)
        {
            if (_lruMap.TryGetValue(key, out var existing))
            {
                _currentCacheBytes -= existing.Value.Data.LongLength;
                _lruList.Remove(existing);
                _lruMap.Remove(key);
            }

            while (_currentCacheBytes + data.LongLength > MaxCacheBytes && _lruList.Last is { } oldest)
            {
                _currentCacheBytes -= oldest.Value.Data.LongLength;
                _lruMap.Remove(oldest.Value.Key);
                _lruList.RemoveLast();
            }

            var node = _lruList.AddFirst((key, data));
            _lruMap[key] = node;
            _currentCacheBytes += data.LongLength;
        }
    }

    private void RemoveFromCache(string key)
    {
        lock (_cacheLock)
        {
            if (_lruMap.TryGetValue(key, out var node))
            {
                _currentCacheBytes -= node.Value.Data.LongLength;
                _lruList.Remove(node);
                _lruMap.Remove(key);
            }
        }
    }
}
