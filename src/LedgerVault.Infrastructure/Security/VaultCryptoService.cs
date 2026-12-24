using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Security;

/// <summary>
/// Provides Recovery Key generation/wrapping (AES-256-GCM + PBKDF2-HMAC-SHA512)
/// and standalone DPAPI-independent .lvbackup encryption/decryption.
/// </summary>
public sealed class VaultCryptoService(
    IAppPaths appPaths,
    IAuditLogService auditLogService,
    ILogger<VaultCryptoService> logger,
    int kdfIterations = VaultCryptoService.DefaultKdfIterations) : IVaultCryptoService
{
    public const int DefaultKdfIterations = 310_000;
    public const int MinKdfIterations = 10_000;
    public const string RecoveryEnvelopeFileName = "vault.recovery.envelope";

    private const int KeySizeBytes = 32;
    private const int SaltSizeBytes = 16;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int ShortRecoveryEntropyBytes = 8;  // 8 entropy + 2 checksum = 10 bytes = 16 Base32 chars (4 x 4)
    private const int ShortRecoveryChecksumBytes = 2;
    private const int ShortRecoveryPayloadBytes = ShortRecoveryEntropyBytes + ShortRecoveryChecksumBytes;

    private const int LegacyChecksumSizeBytes = 3; // 32 entropy + 3 checksum = 35 bytes = 56 Base32 chars (8 x 7)
    private const int LegacyRecoveryPayloadBytes = KeySizeBytes + LegacyChecksumSizeBytes;
    private const byte FormatVersion = 1;
    private const byte KdfPbkdf2Sha512 = 1;
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    private static readonly byte[] RecoveryMagic = "LVRCV1"u8.ToArray();
    private static readonly byte[] BackupMagic = "LVBKP1"u8.ToArray();

    private readonly int _iterations = Math.Max(kdfIterations, MinKdfIterations);

    public string GenerateRecoveryKey()
    {
        // Full 256-bit entropy (32 bytes) + 3 bytes SHA-256 checksum = 35 bytes = 56 Base32 chars (8 groups of 7).
        var raw = new byte[LegacyRecoveryPayloadBytes];
        try
        {
            RandomNumberGenerator.Fill(raw.AsSpan(0, KeySizeBytes));
            var checksum = SHA256.HashData(raw.AsSpan(0, KeySizeBytes));
            checksum.AsSpan(0, LegacyChecksumSizeBytes).CopyTo(raw.AsSpan(KeySizeBytes, LegacyChecksumSizeBytes));

            var encoded = Base32Encode(raw);
            return string.Join('-',
                encoded.Substring(0, 7),
                encoded.Substring(7, 7),
                encoded.Substring(14, 7),
                encoded.Substring(21, 7),
                encoded.Substring(28, 7),
                encoded.Substring(35, 7),
                encoded.Substring(42, 7),
                encoded.Substring(49, 7));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    public bool ValidateRecoveryKeyFormat(string recoveryKey)
    {
        if (!TryDecodeRecoveryKey(recoveryKey, out var entropyBytes))
        {
            return false;
        }

        CryptographicOperations.ZeroMemory(entropyBytes);
        return true;
    }

    public async Task<Result<RecoveryKeyEnvelopeInfo>> CreateRecoveryEnvelopeAsync(
        string vaultId,
        ReadOnlyMemory<byte> masterKey,
        CancellationToken ct = default)
    {
        var result = await WriteRecoveryEnvelopeInternalAsync(vaultId, masterKey, isRotation: false, ct)
            .ConfigureAwait(false);
        return result;
    }

    public async Task<Result<RecoveryKeyEnvelopeInfo>> RotateRecoveryKeyAsync(
        string vaultId,
        ReadOnlyMemory<byte> masterKey,
        CancellationToken ct = default)
    {
        var result = await WriteRecoveryEnvelopeInternalAsync(vaultId, masterKey, isRotation: true, ct)
            .ConfigureAwait(false);
        return result;
    }

    public async Task<Result<byte[]>> UnwrapMasterKeyWithRecoveryKeyAsync(
        string vaultId,
        string recoveryKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(vaultId))
        {
            return ErrorCatalog.Fail<byte[]>(ErrorCodes.ValidationRequired);
        }

        if (!TryDecodeRecoveryKey(recoveryKey, out var keyMaterial))
        {
            return ErrorCatalog.Fail<byte[]>(ErrorCodes.CryptoInvalidRecoveryKey);
        }

        var envelopePath = GetRecoveryEnvelopePath(vaultId);
        if (!File.Exists(envelopePath))
        {
            CryptographicOperations.ZeroMemory(keyMaterial);
            return ErrorCatalog.Fail<byte[]>(ErrorCodes.IoFileNotFound);
        }

        byte[]? derivedKey = null;
        try
        {
            var envelopeBytes = await File.ReadAllBytesAsync(envelopePath, ct).ConfigureAwait(false);
            if (!TryParseEnvelope(
                    envelopeBytes,
                    RecoveryMagic,
                    out var iterations,
                    out var salt,
                    out var nonce,
                    out var tag,
                    out var ciphertext,
                    out var headerBytes))
            {
                return ErrorCatalog.Fail<byte[]>(ErrorCodes.CryptoInvalidRecoveryKey);
            }

            derivedKey = DeriveKey(keyMaterial, salt, iterations);
            var aad = CombineAad(headerBytes, vaultId);
            var plaintext = new byte[ciphertext.Length];

            using var aesGcm = new AesGcm(derivedKey, TagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, aad);

            if (plaintext.Length != KeySizeBytes)
            {
                CryptographicOperations.ZeroMemory(plaintext);
                return ErrorCatalog.Fail<byte[]>(ErrorCodes.CryptoInvalidRecoveryKey);
            }

            return Result<byte[]>.Ok(plaintext);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (CryptographicException ex)
        {
            logger.LogWarning(ex, "Failed to unwrap recovery envelope for vault {VaultId}.", vaultId);
            return ErrorCatalog.Fail<byte[]>(ErrorCodes.CryptoInvalidRecoveryKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyMaterial);
            if (derivedKey is not null)
            {
                CryptographicOperations.ZeroMemory(derivedKey);
            }
        }
    }

    public Task<Result<byte[]>> EncryptBackupPayloadAsync(
        ReadOnlyMemory<byte> plaintextPayload,
        string backupPassword,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (Guards.BackupPassword(backupPassword) is { } pwdError)
        {
            return Task.FromResult(Result<byte[]>.Fail(pwdError));
        }

        var passwordBytes = Encoding.UTF8.GetBytes(backupPassword);
        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[]? derivedKey = null;

        try
        {
            ct.ThrowIfCancellationRequested();
            derivedKey = DeriveKey(passwordBytes, salt, _iterations);
            var header = BuildHeader(BackupMagic, _iterations, salt);
            var ciphertext = new byte[plaintextPayload.Length];
            var tag = new byte[TagSizeBytes];

            using var aesGcm = new AesGcm(derivedKey, TagSizeBytes);
            aesGcm.Encrypt(nonce, plaintextPayload.Span, ciphertext, tag, header);

            var package = SerializeEnvelope(header, nonce, tag, ciphertext);
            return Task.FromResult(Result<byte[]>.Ok(package));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (CryptographicException ex)
        {
            logger.LogError(ex, "Backup payload encryption failed.");
            return Task.FromResult(ErrorCatalog.Fail<byte[]>(ErrorCodes.InternalUnexpected));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            if (derivedKey is not null)
            {
                CryptographicOperations.ZeroMemory(derivedKey);
            }
        }
    }

    public Task<Result<byte[]>> DecryptBackupPayloadAsync(
        ReadOnlyMemory<byte> encryptedPackage,
        string backupPassword,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (Guards.BackupPassword(backupPassword) is { } pwdError)
        {
            return Task.FromResult(Result<byte[]>.Fail(pwdError));
        }

        if (!TryParseEnvelope(
                encryptedPackage.Span,
                BackupMagic,
                out var iterations,
                out var salt,
                out var nonce,
                out var tag,
                out var ciphertext,
                out var headerBytes))
        {
            return Task.FromResult(ErrorCatalog.Fail<byte[]>(ErrorCodes.CryptoDecryptFailed));
        }

        var passwordBytes = Encoding.UTF8.GetBytes(backupPassword);
        byte[]? derivedKey = null;

        try
        {
            ct.ThrowIfCancellationRequested();
            derivedKey = DeriveKey(passwordBytes, salt, iterations);
            var plaintext = new byte[ciphertext.Length];

            using var aesGcm = new AesGcm(derivedKey, TagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, headerBytes);

            return Task.FromResult(Result<byte[]>.Ok(plaintext));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (CryptographicException ex)
        {
            logger.LogWarning(ex, "Backup payload decryption failed (invalid password or tampered file).");
            return Task.FromResult(ErrorCatalog.Fail<byte[]>(ErrorCodes.CryptoDecryptFailed));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            if (derivedKey is not null)
            {
                CryptographicOperations.ZeroMemory(derivedKey);
            }
        }
    }

    public async Task<Result<Unit>> EncryptBackupFileAsync(
        string sourceFilePath,
        string destinationBackupPath,
        string backupPassword,
        CancellationToken ct = default)
    {
        if (Guards.BackupPassword(backupPassword) is { } pwdError)
        {
            return Result<Unit>.Fail(pwdError);
        }

        if (!File.Exists(sourceFilePath))
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileNotFound);
        }

        var tempDest = destinationBackupPath + ".tmp";
        byte[]? plaintext = null;
        try
        {
            plaintext = await File.ReadAllBytesAsync(sourceFilePath, ct).ConfigureAwait(false);
            var encryptedResult = await EncryptBackupPayloadAsync(plaintext, backupPassword, ct).ConfigureAwait(false);
            if (!encryptedResult.IsSuccess || encryptedResult.Value is null)
            {
                return Result<Unit>.Fail(encryptedResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationBackupPath))!);
            await File.WriteAllBytesAsync(tempDest, encryptedResult.Value, ct).ConfigureAwait(false);
            File.Move(tempDest, destinationBackupPath, overwrite: true);

            return Result<Unit>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempDest);
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            TryDeleteFile(tempDest);
            logger.LogError(ex, "Access denied encrypting backup file.");
            return ErrorCatalog.Fail<Unit>(ErrorCodes.OsPermDenied);
        }
        catch (IOException ex)
        {
            TryDeleteFile(tempDest);
            logger.LogError(ex, "IO failure encrypting backup file.");
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileLocked, isRetryable: true);
        }
        finally
        {
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    public async Task<Result<Unit>> DecryptBackupFileAsync(
        string sourceBackupPath,
        string destinationFilePath,
        string backupPassword,
        CancellationToken ct = default)
    {
        if (Guards.BackupPassword(backupPassword) is { } pwdError)
        {
            return Result<Unit>.Fail(pwdError);
        }

        if (!File.Exists(sourceBackupPath))
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileNotFound);
        }

        var tempDest = destinationFilePath + ".tmp";
        byte[]? plaintext = null;
        try
        {
            var package = await File.ReadAllBytesAsync(sourceBackupPath, ct).ConfigureAwait(false);
            var decryptedResult = await DecryptBackupPayloadAsync(package, backupPassword, ct).ConfigureAwait(false);
            if (!decryptedResult.IsSuccess || decryptedResult.Value is null)
            {
                return Result<Unit>.Fail(decryptedResult.Error ?? ErrorCatalog.Create(ErrorCodes.CryptoDecryptFailed));
            }

            plaintext = decryptedResult.Value;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationFilePath))!);
            await File.WriteAllBytesAsync(tempDest, plaintext, ct).ConfigureAwait(false);
            File.Move(tempDest, destinationFilePath, overwrite: true);

            return Result<Unit>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempDest);
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            TryDeleteFile(tempDest);
            logger.LogError(ex, "Access denied decrypting backup file.");
            return ErrorCatalog.Fail<Unit>(ErrorCodes.OsPermDenied);
        }
        catch (IOException ex)
        {
            TryDeleteFile(tempDest);
            logger.LogError(ex, "IO failure decrypting backup file.");
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileLocked, isRetryable: true);
        }
        finally
        {
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    private async Task<Result<RecoveryKeyEnvelopeInfo>> WriteRecoveryEnvelopeInternalAsync(
        string vaultId,
        ReadOnlyMemory<byte> masterKey,
        bool isRotation,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(vaultId) || masterKey.Length != KeySizeBytes)
        {
            return ErrorCatalog.Fail<RecoveryKeyEnvelopeInfo>(ErrorCodes.ValidationRequired);
        }

        var recoveryKey = GenerateRecoveryKey();
        if (!TryDecodeRecoveryKey(recoveryKey, out var keyMaterial))
        {
            return ErrorCatalog.Fail<RecoveryKeyEnvelopeInfo>(ErrorCodes.InternalUnexpected);
        }

        var vaultDir = appPaths.GetVaultDirectory(vaultId);
        var envelopePath = GetRecoveryEnvelopePath(vaultId);
        var tempPath = envelopePath + ".tmp";
        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[]? derivedKey = null;

        try
        {
            Directory.CreateDirectory(vaultDir);
            derivedKey = DeriveKey(keyMaterial, salt, _iterations);
            var header = BuildHeader(RecoveryMagic, _iterations, salt);
            var aad = CombineAad(header, vaultId);
            var ciphertext = new byte[KeySizeBytes];
            var tag = new byte[TagSizeBytes];

            using var aesGcm = new AesGcm(derivedKey, TagSizeBytes);
            aesGcm.Encrypt(nonce, masterKey.Span, ciphertext, tag, aad);

            var envelopeBytes = SerializeEnvelope(header, nonce, tag, ciphertext);
            await File.WriteAllBytesAsync(tempPath, envelopeBytes, ct).ConfigureAwait(false);
            File.Move(tempPath, envelopePath, overwrite: true);

            var createdAt = DateTimeOffset.UtcNow.ToString("O");
            await TryWriteAuditAsync(
                vaultId,
                isRotation ? AuditEventCodes.RecoveryKeyRotated : AuditEventCodes.RecoveryKeyGenerated,
                ct).ConfigureAwait(false);

            return Result<RecoveryKeyEnvelopeInfo>.Ok(
                new RecoveryKeyEnvelopeInfo(recoveryKey, envelopePath, createdAt));
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            TryDeleteFile(tempPath);
            logger.LogError(ex, "Access denied writing recovery envelope for vault {VaultId}.", vaultId);
            return ErrorCatalog.Fail<RecoveryKeyEnvelopeInfo>(ErrorCodes.OsPermDenied);
        }
        catch (CryptographicException ex)
        {
            TryDeleteFile(tempPath);
            logger.LogError(ex, "Cryptographic failure writing recovery envelope for vault {VaultId}.", vaultId);
            return ErrorCatalog.Fail<RecoveryKeyEnvelopeInfo>(ErrorCodes.InternalUnexpected);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyMaterial);
            if (derivedKey is not null)
            {
                CryptographicOperations.ZeroMemory(derivedKey);
            }
        }
    }

    private async Task TryWriteAuditAsync(string vaultId, string eventCode, CancellationToken ct)
    {
        // Only append when the vault DB already exists (during initial creation it may be written right after bootstrap).
        if (!File.Exists(appPaths.GetVaultDatabasePath(vaultId)))
        {
            return;
        }

        _ = await auditLogService.AppendAsync(vaultId, eventCode, "vault", vaultId, null, ct).ConfigureAwait(false);
    }

    private string GetRecoveryEnvelopePath(string vaultId) =>
        Path.Combine(appPaths.GetVaultDirectory(vaultId), RecoveryEnvelopeFileName);

    private static byte[] DeriveKey(byte[] passwordOrKey, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(
            passwordOrKey,
            salt,
            iterations,
            HashAlgorithmName.SHA512,
            KeySizeBytes);

    private static byte[] BuildHeader(byte[] magic, int iterations, byte[] salt)
    {
        // Header: magic (6) + version (1) + kdf (1) + iterations (4) + salt (16) = 28 bytes
        var header = new byte[magic.Length + 1 + 1 + 4 + SaltSizeBytes];
        var offset = 0;
        magic.CopyTo(header, offset);
        offset += magic.Length;
        header[offset++] = FormatVersion;
        header[offset++] = KdfPbkdf2Sha512;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(offset, 4), iterations);
        offset += 4;
        salt.CopyTo(header, offset);
        return header;
    }

    private static byte[] SerializeEnvelope(byte[] header, byte[] nonce, byte[] tag, byte[] ciphertext)
    {
        var total = header.Length + NonceSizeBytes + TagSizeBytes + 4 + ciphertext.Length;
        var buffer = new byte[total];
        var offset = 0;

        header.CopyTo(buffer, offset);
        offset += header.Length;
        nonce.CopyTo(buffer, offset);
        offset += NonceSizeBytes;
        tag.CopyTo(buffer, offset);
        offset += TagSizeBytes;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), ciphertext.Length);
        offset += 4;
        ciphertext.CopyTo(buffer, offset);
        return buffer;
    }

    private static bool TryParseEnvelope(
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> expectedMagic,
        out int iterations,
        out byte[] salt,
        out byte[] nonce,
        out byte[] tag,
        out byte[] ciphertext,
        out byte[] headerBytes)
    {
        iterations = 0;
        salt = [];
        nonce = [];
        tag = [];
        ciphertext = [];
        headerBytes = [];

        var headerLength = expectedMagic.Length + 1 + 1 + 4 + SaltSizeBytes;
        var minTotal = headerLength + NonceSizeBytes + TagSizeBytes + 4;
        if (data.Length < minTotal)
        {
            return false;
        }

        if (!data[..expectedMagic.Length].SequenceEqual(expectedMagic))
        {
            return false;
        }

        var version = data[expectedMagic.Length];
        var kdf = data[expectedMagic.Length + 1];
        if (version != FormatVersion || kdf != KdfPbkdf2Sha512)
        {
            return false;
        }

        iterations = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(expectedMagic.Length + 2, 4));
        if (iterations < MinKdfIterations || iterations > 5_000_000)
        {
            return false;
        }

        headerBytes = data[..headerLength].ToArray();
        salt = data.Slice(expectedMagic.Length + 6, SaltSizeBytes).ToArray();

        var offset = headerLength;
        nonce = data.Slice(offset, NonceSizeBytes).ToArray();
        offset += NonceSizeBytes;
        tag = data.Slice(offset, TagSizeBytes).ToArray();
        offset += TagSizeBytes;

        var cipherLen = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4));
        offset += 4;
        if (cipherLen < 0 || offset + cipherLen != data.Length)
        {
            return false;
        }

        ciphertext = data.Slice(offset, cipherLen).ToArray();
        return true;
    }

    private static byte[] CombineAad(byte[] headerBytes, string vaultId)
    {
        var vaultBytes = Encoding.UTF8.GetBytes(vaultId);
        var aad = new byte[headerBytes.Length + vaultBytes.Length];
        headerBytes.CopyTo(aad, 0);
        vaultBytes.CopyTo(aad, headerBytes.Length);
        return aad;
    }

    private static bool TryDecodeRecoveryKey(string? recoveryKey, out byte[] entropyBytes)
    {
        entropyBytes = [];
        if (string.IsNullOrWhiteSpace(recoveryKey))
        {
            return false;
        }

        var cleaned = new string(recoveryKey
            .Where(c => c != '-' && !char.IsWhiteSpace(c))
            .Select(char.ToUpperInvariant)
            .ToArray());

        int entropyLen;
        int checksumLen;
        int payloadLen;
        if (cleaned.Length == 16)
        {
            entropyLen = ShortRecoveryEntropyBytes;
            checksumLen = ShortRecoveryChecksumBytes;
            payloadLen = ShortRecoveryPayloadBytes;
        }
        else if (cleaned.Length == 56)
        {
            entropyLen = KeySizeBytes;
            checksumLen = LegacyChecksumSizeBytes;
            payloadLen = LegacyRecoveryPayloadBytes;
        }
        else
        {
            return false;
        }

        if (!TryBase32Decode(cleaned, payloadLen, out var raw))
        {
            return false;
        }

        try
        {
            var expectedChecksum = SHA256.HashData(raw.AsSpan(0, entropyLen)).AsSpan(0, checksumLen);
            var actualChecksum = raw.AsSpan(entropyLen, checksumLen);
            if (!CryptographicOperations.FixedTimeEquals(expectedChecksum, actualChecksum))
            {
                return false;
            }

            entropyBytes = raw.AsSpan(0, entropyLen).ToArray();
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    private static string Base32Encode(ReadOnlySpan<byte> data)
    {
        var outputLength = (data.Length * 8 + 4) / 5;
        var chars = new char[outputLength];
        var buffer = 0;
        var bitsLeft = 0;
        var outIndex = 0;

        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                chars[outIndex++] = Base32Alphabet[(buffer >> bitsLeft) & 0x1F];
            }
        }

        if (bitsLeft > 0)
        {
            chars[outIndex++] = Base32Alphabet[(buffer << (5 - bitsLeft)) & 0x1F];
        }

        return new string(chars, 0, outIndex);
    }

    private static bool TryBase32Decode(string encoded, int expectedByteLength, out byte[] decoded)
    {
        decoded = [];
        var result = new byte[expectedByteLength];
        var buffer = 0;
        var bitsLeft = 0;
        var outIndex = 0;

        foreach (var c in encoded)
        {
            var value = Base32Alphabet.IndexOf(c, StringComparison.Ordinal);
            if (value < 0)
            {
                CryptographicOperations.ZeroMemory(result);
                return false;
            }

            buffer = (buffer << 5) | value;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                if (outIndex >= expectedByteLength)
                {
                    CryptographicOperations.ZeroMemory(result);
                    return false;
                }

                result[outIndex++] = (byte)((buffer >> bitsLeft) & 0xFF);
            }
        }

        if (outIndex != expectedByteLength)
        {
            CryptographicOperations.ZeroMemory(result);
            return false;
        }

        decoded = result;
        return true;
    }

    private static void TryDeleteFile(string path)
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
            // Best-effort temp cleanup.
        }
    }
}
