using System.Security.Cryptography;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Infrastructure.Database;
using Microsoft.Extensions.Logging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace LedgerVault.Infrastructure.Storage;

/// <summary>
/// AES-256-GCM encrypted Receipt Vault with magic bytes validation,
/// automatic image resize/compression (max 1920px, JPEG 80%, EXIF stripped),
/// and strict <= 20 MB zeroed-on-eviction LRU memory cache.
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
    private const uint MaxImageDimension = 1920;
    private const double JpegQuality = 0.80;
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
        if (string.IsNullOrWhiteSpace(sourceFilePath))
        {
            return Result<Receipt>.Fail(ErrorCodes.IoFileNotFound, ErrorI18nKeys.IoFileNotFound);
        }

        var externalCheck = pathValidator.ValidateExternalPath(sourceFilePath, AllowedReceiptExts);
        if (!externalCheck.IsSuccess || externalCheck.Value is null)
        {
            return Result<Receipt>.Fail(externalCheck.Error ?? ErrorCatalog.Create(ErrorCodes.IoPathTraversal));
        }

        sourceFilePath = externalCheck.Value;
        if (!File.Exists(sourceFilePath))
        {
            return Result<Receipt>.Fail(ErrorCodes.IoFileNotFound, ErrorI18nKeys.IoFileNotFound);
        }

        var ext = Path.GetExtension(sourceFilePath).ToLowerInvariant();

        var fileInfo = new FileInfo(sourceFilePath);
        if (fileInfo.Length > MaxReceiptSizeBytes)
        {
            return Result<Receipt>.Fail(ErrorCodes.IoFileTooLarge, ErrorI18nKeys.IoFileTooLarge);
        }

        var originalBytes = await File.ReadAllBytesAsync(sourceFilePath, ct).ConfigureAwait(false);
        if (!HasValidMagicBytes(originalBytes, ext))
        {
            return Result<Receipt>.Fail(ErrorCodes.IoImageDecodeFailed, ErrorI18nKeys.IoImageDecodeFailed);
        }

        var payloadToEncrypt = originalBytes;
        var mime = ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".pdf" => "application/pdf",
            _ => "image/jpeg"
        };

        if (ext != ".pdf")
        {
            var compressed = await TryCompressAndStripExifAsync(originalBytes, ct).ConfigureAwait(false);
            if (compressed is not null)
            {
                payloadToEncrypt = compressed;
                mime = "image/jpeg";
            }
        }

        var keyRes = await keyStore.GetOrCreateVaultKeyAsync(vaultId, ct).ConfigureAwait(false);
        if (!keyRes.IsSuccess || keyRes.Value is null)
        {
            return Result<Receipt>.Fail(
                keyRes.Error ?? new AppError(ErrorCodes.CryptoKeyUnavailable, ErrorI18nKeys.CryptoKeyUnavailable));
        }

        var sha256 = Convert.ToHexString(SHA256.HashData(payloadToEncrypt));
        var id = $"rcpt_{Guid.NewGuid():N}";
        var now = DateTimeOffset.UtcNow;
        var relPath = Path.Combine("receipts", now.ToString("yyyy"), now.ToString("MM"), $"{id}.lvrcpt");

        var vaultDir = appPaths.GetVaultDirectory(vaultId);
        var fullTarget = Path.Combine(vaultDir, relPath);
        var safeCheck = pathValidator.ValidateUnderRoot(fullTarget, vaultDir);
        if (!safeCheck.IsSuccess)
        {
            CryptographicOperations.ZeroMemory(keyRes.Value);
            return Result<Receipt>.Fail(safeCheck.Error!.Value);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullTarget)!);

        // Encrypt with AES-256-GCM: [12-byte nonce][16-byte tag][ciphertext]
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var ciphertext = new byte[payloadToEncrypt.Length];
        try
        {
            using var aes = new AesGcm(keyRes.Value, 16);
            aes.Encrypt(nonce, payloadToEncrypt, ciphertext, tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyRes.Value);
        }

        var package = new byte[12 + 16 + ciphertext.Length];
        System.Buffer.BlockCopy(nonce, 0, package, 0, 12);
        System.Buffer.BlockCopy(tag, 0, package, 12, 16);
        System.Buffer.BlockCopy(ciphertext, 0, package, 28, ciphertext.Length);

        await File.WriteAllBytesAsync(fullTarget, package, ct).ConfigureAwait(false);

        var nowUtc = now.ToString("O");

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                TryDeleteOrphanFile(fullTarget);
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
            cmd.Parameters.AddWithValue("@orig", originalBytes.LongLength);
            cmd.Parameters.AddWithValue("@stored", package.LongLength);
            cmd.Parameters.AddWithValue("@sha", sha256);
            cmd.Parameters.AddWithValue("@now", nowUtc);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<Receipt>.Ok(new Receipt(id, entryId, relPath, mime, originalBytes.LongLength, package.LongLength, sha256, true, nowUtc));
        }
        catch (Exception ex)
        {
            TryDeleteOrphanFile(fullTarget);
            logger.LogError(ex, "Failed to persist receipt metadata for {ReceiptId}; cleaned up orphan file.", id);
            return Result<Receipt>.Fail(ErrorCodes.DbConstraintViolation, ErrorI18nKeys.DbConstraintViolation);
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
                return Result<byte[]>.Ok(node.Value.Data.ToArray());
            }
        }

        Receipt? rcpt = null;
        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<byte[]>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using (var conn = connRes.Value)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, entry_id, relative_path, original_mime, original_size_bytes, stored_size_bytes, sha256, is_encrypted, created_at
                FROM receipts
                WHERE id = @id
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("@id", receiptId);
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                rcpt = new Receipt(
                    r.GetString(0),
                    r.IsDBNull(1) ? string.Empty : r.GetString(1),
                    r.GetString(2),
                    r.GetString(3),
                    r.GetInt64(4),
                    r.GetInt64(5),
                    r.GetString(6),
                    r.GetInt32(7) == 1,
                    r.GetString(8));
            }
        }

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

            if (!string.IsNullOrWhiteSpace(rcpt.Sha256))
            {
                var actualSha = Convert.ToHexString(SHA256.HashData(plain));
                if (!string.Equals(actualSha, rcpt.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    CryptographicOperations.ZeroMemory(plain);
                    logger.LogError("Receipt SHA-256 integrity mismatch for {ReceiptId}.", receiptId);
                    return Result<byte[]>.Fail(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed);
                }
            }

            PutInLruCache(cacheKey, plain);
            return Result<byte[]>.Ok(plain.ToArray());
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to decrypt receipt {ReceiptId}.", receiptId);
            return Result<byte[]>.Fail(ErrorCodes.CryptoDecryptFailed, ErrorI18nKeys.CryptoDecryptFailed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyRes.Value);
        }
    }

    private static void TryDeleteOrphanFile(string path)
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
            // Ignore cleanup errors.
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
            foreach (var item in _lruList)
            {
                CryptographicOperations.ZeroMemory(item.Data);
            }

            _lruList.Clear();
            _lruMap.Clear();
            _currentCacheBytes = 0;
        }
    }

    public static bool HasValidMagicBytes(ReadOnlySpan<byte> bytes, string extension)
    {
        if (bytes.Length < 4)
        {
            return false;
        }

        return extension.ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
            ".png" => bytes.Length >= 8
                && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
                && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A,
            ".webp" => bytes.Length >= 12
                && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
                && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P',
            ".pdf" => bytes.Length >= 5
                && bytes[0] == (byte)'%' && bytes[1] == (byte)'P' && bytes[2] == (byte)'D' && bytes[3] == (byte)'F' && bytes[4] == (byte)'-',
            _ => false
        };
    }

    private async Task<byte[]?> TryCompressAndStripExifAsync(byte[] imageBytes, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            using var inputStream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(inputStream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(imageBytes);
                await writer.StoreAsync().AsTask(ct).ConfigureAwait(false);
                await writer.FlushAsync().AsTask(ct).ConfigureAwait(false);
                writer.DetachStream();
            }

            inputStream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(inputStream).AsTask(ct).ConfigureAwait(false);
            var srcWidth = decoder.PixelWidth;
            var srcHeight = decoder.PixelHeight;

            var transform = new BitmapTransform();
            var maxEdge = Math.Max(srcWidth, srcHeight);
            if (maxEdge > MaxImageDimension)
            {
                var scale = (double)MaxImageDimension / maxEdge;
                transform.ScaledWidth = Math.Max(1u, (uint)Math.Round(srcWidth * scale));
                transform.ScaledHeight = Math.Max(1u, (uint)Math.Round(srcHeight * scale));
                transform.InterpolationMode = BitmapInterpolationMode.Fant;
            }

            var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                transform,
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.DoNotColorManage).AsTask(ct).ConfigureAwait(false);

            var outWidth = transform.ScaledWidth > 0 ? transform.ScaledWidth : srcWidth;
            var outHeight = transform.ScaledHeight > 0 ? transform.ScaledHeight : srcHeight;

            using var outputStream = new InMemoryRandomAccessStream();
            var propertySet = new BitmapPropertySet
            {
                ["ImageQuality"] = new BitmapTypedValue(JpegQuality, Windows.Foundation.PropertyType.Single)
            };
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, outputStream, propertySet)
                .AsTask(ct).ConfigureAwait(false);

            // Re-encoding fresh pixel buffer strips all original EXIF/GPS metadata.
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                outWidth,
                outHeight,
                96.0,
                96.0,
                pixelData.DetachPixelData());
            await encoder.FlushAsync().AsTask(ct).ConfigureAwait(false);

            outputStream.Seek(0);
            var compressed = new byte[outputStream.Size];
            using (var reader = new DataReader(outputStream.GetInputStreamAt(0)))
            {
                await reader.LoadAsync((uint)compressed.Length).AsTask(ct).ConfigureAwait(false);
                reader.ReadBytes(compressed);
                reader.DetachStream();
            }

            return compressed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Fall back safely if Windows Imaging codec is unavailable in headless/test environments.
            logger.LogWarning(ex, "Image compression/EXIF strip fallback triggered; storing validated original bytes.");
            return null;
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
                CryptographicOperations.ZeroMemory(existing.Value.Data);
                _lruList.Remove(existing);
                _lruMap.Remove(key);
            }

            while (_currentCacheBytes + data.LongLength > MaxCacheBytes && _lruList.Last is { } oldest)
            {
                _currentCacheBytes -= oldest.Value.Data.LongLength;
                CryptographicOperations.ZeroMemory(oldest.Value.Data);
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
                CryptographicOperations.ZeroMemory(node.Value.Data);
                _lruList.Remove(node);
                _lruMap.Remove(key);
            }
        }
    }
}
