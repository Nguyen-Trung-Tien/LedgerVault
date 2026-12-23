using System.Security.Cryptography;
using System.Text;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class VaultCryptoAndFileGuardTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_unit_sec_{Guid.NewGuid():N}");

    [Fact]
    public async Task RecoveryKey_Generate_Wrap_Unwrap_And_Rotate_WorkCorrectly()
    {
        var paths = new AppPaths(_tempRoot);
        var crypto = new VaultCryptoService(
            paths,
            new NoOpAuditLogService(),
            NullLogger<VaultCryptoService>.Instance,
            kdfIterations: VaultCryptoService.MinKdfIterations);

        const string vaultId = "vault-alpha";
        var masterKey = RandomNumberGenerator.GetBytes(32);

        // Create envelope
        var env1 = await crypto.CreateRecoveryEnvelopeAsync(vaultId, masterKey);
        Assert.True(env1.IsSuccess);
        Assert.NotNull(env1.Value);
        Assert.True(File.Exists(env1.Value.EnvelopePath));
        Assert.Matches(@"^[A-Z2-7]{4}-[A-Z2-7]{4}-[A-Z2-7]{4}-[A-Z2-7]{4}$", env1.Value.RecoveryKeyFormatted);
        Assert.True(crypto.ValidateRecoveryKeyFormat(env1.Value.RecoveryKeyFormatted));
        Assert.False(crypto.ValidateRecoveryKeyFormat("INVALID-KEY"));

        // Unwrap with correct key (lowercase + spaces still accepted)
        var normalizedInput = env1.Value.RecoveryKeyFormatted.ToLowerInvariant().Replace('-', ' ');
        var unwrapped = await crypto.UnwrapMasterKeyWithRecoveryKeyAsync(vaultId, normalizedInput);
        Assert.True(unwrapped.IsSuccess);
        Assert.Equal(masterKey, unwrapped.Value);

        // Wrong checksum / tampered recovery key fails
        var tamperedKey = env1.Value.RecoveryKeyFormatted[..^1] + (env1.Value.RecoveryKeyFormatted[^1] == 'A' ? 'B' : 'A');
        var badKeyResult = await crypto.UnwrapMasterKeyWithRecoveryKeyAsync(vaultId, tamperedKey);
        Assert.False(badKeyResult.IsSuccess);
        Assert.Equal(ErrorCodes.CryptoInvalidRecoveryKey, badKeyResult.Error?.Code);

        // Rotate invalidates old recovery key and accepts new one
        var env2 = await crypto.RotateRecoveryKeyAsync(vaultId, masterKey);
        Assert.True(env2.IsSuccess);
        var oldKeyAttempt = await crypto.UnwrapMasterKeyWithRecoveryKeyAsync(vaultId, env1.Value.RecoveryKeyFormatted);
        Assert.False(oldKeyAttempt.IsSuccess);
        Assert.Equal(ErrorCodes.CryptoInvalidRecoveryKey, oldKeyAttempt.Error?.Code);

        var newKeyAttempt = await crypto.UnwrapMasterKeyWithRecoveryKeyAsync(vaultId, env2.Value!.RecoveryKeyFormatted);
        Assert.True(newKeyAttempt.IsSuccess);
        Assert.Equal(masterKey, newKeyAttempt.Value);
    }

    [Fact]
    public async Task BackupPayload_Encrypt_Decrypt_RejectsWeakPassword_WrongPassword_AndTampering()
    {
        var paths = new AppPaths(_tempRoot);
        var crypto = new VaultCryptoService(
            paths,
            new NoOpAuditLogService(),
            NullLogger<VaultCryptoService>.Instance,
            kdfIterations: VaultCryptoService.MinKdfIterations);

        var payload = Encoding.UTF8.GetBytes("{\"vault\":\"ledger\",\"balanceMinor\":123456789}");

        // Weak password rejected
        var weak = await crypto.EncryptBackupPayloadAsync(payload, "short");
        Assert.False(weak.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationRequired, weak.Error?.Code);

        // Valid encryption & decryption
        const string password = "BackupPassword!2026";
        var encrypted = await crypto.EncryptBackupPayloadAsync(payload, password);
        Assert.True(encrypted.IsSuccess);
        Assert.NotEqual(payload, encrypted.Value);

        var decrypted = await crypto.DecryptBackupPayloadAsync(encrypted.Value!, password);
        Assert.True(decrypted.IsSuccess);
        Assert.Equal(payload, decrypted.Value);

        // Wrong password fails with CRYPTO_DECRYPT_FAILED
        var wrongPwd = await crypto.DecryptBackupPayloadAsync(encrypted.Value!, "WrongPassword!2026");
        Assert.False(wrongPwd.IsSuccess);
        Assert.Equal(ErrorCodes.CryptoDecryptFailed, wrongPwd.Error?.Code);

        // Tampered ciphertext byte fails GCM auth
        var tampered = (byte[])encrypted.Value!.Clone();
        tampered[^1] ^= 0xFF;
        var tamperedResult = await crypto.DecryptBackupPayloadAsync(tampered, password);
        Assert.False(tamperedResult.IsSuccess);
        Assert.Equal(ErrorCodes.CryptoDecryptFailed, tamperedResult.Error?.Code);
    }

    [Fact]
    public async Task FileSystemGuard_BlocksTraversal_Oversize_BadMagic_AndChecksWritable()
    {
        var validator = new SafePathValidator();
        var guard = new FileSystemGuard(validator, NullLogger<FileSystemGuard>.Instance);

        var root = Path.Combine(_tempRoot, "receipts");
        Directory.CreateDirectory(root);

        // Path traversal blocked
        var traversal = await guard.ValidateFileAsync(Path.Combine(root, "..", "escape.png"), root);
        Assert.False(traversal.IsSuccess);
        Assert.Equal(ErrorCodes.IoPathTraversal, traversal.Error?.Code);

        // Prefix confusion blocked (root vs root2)
        var sibling = Path.Combine(_tempRoot, "receipts2", "a.png");
        var siblingCheck = await guard.ValidateFileAsync(sibling, root);
        Assert.False(siblingCheck.IsSuccess);
        Assert.Equal(ErrorCodes.IoPathTraversal, siblingCheck.Error?.Code);

        // Size limit check
        var bigFile = Path.Combine(root, "big.csv");
        await File.WriteAllBytesAsync(bigFile, new byte[2048]);
        var oversize = await guard.ValidateFileAsync(
            bigFile,
            root,
            new FileAccessOptions(AllowedExtensions: [".csv"], MaxSizeBytes: 1024, RequireExists: true));
        Assert.False(oversize.IsSuccess);
        Assert.Equal(ErrorCodes.IoFileTooLarge, oversize.Error?.Code);

        // Bad magic bytes rejected for PNG
        var fakePng = Path.Combine(root, "fake.png");
        await File.WriteAllBytesAsync(fakePng, [0x01, 0x02, 0x03, 0x04]);
        var badMagic = await guard.ValidateFileAsync(
            fakePng,
            root,
            new FileAccessOptions(AllowedExtensions: [".png"], RequireExists: true, CheckMagicBytes: true));
        Assert.False(badMagic.IsSuccess);
        Assert.Equal(ErrorCodes.IoImageDecodeFailed, badMagic.Error?.Code);

        // Valid PNG + write permission check passes
        var realPng = Path.Combine(root, "real.png");
        await File.WriteAllBytesAsync(realPng, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ok = await guard.ValidateFileAsync(
            realPng,
            root,
            new FileAccessOptions(
                AllowedExtensions: [".png"],
                MaxSizeBytes: 1024 * 1024,
                RequireExists: true,
                CheckWritePermission: true,
                CheckMagicBytes: true));
        Assert.True(ok.IsSuccess);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private sealed class NoOpAuditLogService : IAuditLogService
    {
        public Task<Result<LedgerVault.Application.Common.Unit>> AppendAsync(
            string vaultId,
            string eventCode,
            string entityType,
            string? entityId = null,
            string? metadataJson = null,
            CancellationToken ct = default) =>
            Task.FromResult(Result<LedgerVault.Application.Common.Unit>.Ok(LedgerVault.Application.Common.Unit.Value));

        public Task<Result<IReadOnlyList<AuditLog>>> GetRecentAsync(
            string vaultId,
            int limit = 100,
            CancellationToken ct = default) =>
            Task.FromResult(Result<IReadOnlyList<AuditLog>>.Ok([]));
    }
}
