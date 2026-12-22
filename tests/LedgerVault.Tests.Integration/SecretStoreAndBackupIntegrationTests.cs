using System.Security.Cryptography;
using System.Text;
using LedgerVault.Application.Common;
using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Integration;

public sealed class SecretStoreAndBackupIntegrationTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_int_sec_{Guid.NewGuid():N}");

    [Fact]
    public async Task DpapiSecretStorePort_RoundTrips_EncryptedAtRest_AndDeletesCleanly()
    {
        var paths = new AppPaths(_tempRoot);
        var store = new DpapiSecretStorePort(paths, new SafePathValidator(), NullLogger<DpapiSecretStorePort>.Instance);

        var secretPlaintext = RandomNumberGenerator.GetBytes(32);
        var stored = await store.StoreSecretAsync("vault-1", "vmk", secretPlaintext);
        Assert.True(stored.IsSuccess);
        Assert.True(await store.ExistsAsync("vault-1", "vmk"));

        // Verify raw file on disk does NOT contain plaintext bytes.
        var secretFiles = Directory.GetFiles(Path.Combine(_tempRoot, "secrets"), "*.dpapi", SearchOption.AllDirectories);
        Assert.Single(secretFiles);
        var rawDiskBytes = await File.ReadAllBytesAsync(secretFiles[0]);
        Assert.NotEqual(secretPlaintext, rawDiskBytes);

        // Retrieve succeeds with exact bytes.
        var retrieved = await store.RetrieveSecretAsync("vault-1", "vmk");
        Assert.True(retrieved.IsSuccess);
        Assert.Equal(secretPlaintext, retrieved.Value);

        // Delete removes file and subsequent retrieve returns CRYPTO_KEY_UNAVAILABLE.
        var deleted = await store.DeleteSecretAsync("vault-1", "vmk");
        Assert.True(deleted.IsSuccess);
        Assert.False(await store.ExistsAsync("vault-1", "vmk"));
        var missing = await store.RetrieveSecretAsync("vault-1", "vmk");
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorCodes.CryptoKeyUnavailable, missing.Error?.Code);
    }

    [Fact]
    public async Task BackupFile_EncryptedWithPassword_RestoresToIndependentDirectory_WithoutDpapi()
    {
        var sourceRoot = Path.Combine(_tempRoot, "machineA");
        var restoreRoot = Path.Combine(_tempRoot, "machineB");
        var sourcePaths = new AppPaths(sourceRoot);
        var restorePaths = new AppPaths(restoreRoot);

        var keyStore = new DpapiKeyStore(sourcePaths, NullLogger<DpapiKeyStore>.Instance);
        using var factory = new SqliteConnectionFactory(sourcePaths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);

        var sourceCrypto = new VaultCryptoService(
            sourcePaths, auditLog, NullLogger<VaultCryptoService>.Instance, VaultCryptoService.MinKdfIterations);
        var restoreCrypto = new VaultCryptoService(
            restorePaths, auditLog, NullLogger<VaultCryptoService>.Instance, VaultCryptoService.MinKdfIterations);

        var sourceFile = Path.Combine(sourceRoot, "snapshot.json");
        var backupFile = Path.Combine(sourceRoot, "export.lvbackup");
        var restoredFile = Path.Combine(restoreRoot, "restored.json");
        var originalContent = Encoding.UTF8.GetBytes("{\"vault\":\"demo\",\"entries\":42}");
        await File.WriteAllBytesAsync(sourceFile, originalContent);

        const string backupPwd = "RestoreOnNewPc#2026";
        var enc = await sourceCrypto.EncryptBackupFileAsync(sourceFile, backupFile, backupPwd);
        Assert.True(enc.IsSuccess);

        var dec = await restoreCrypto.DecryptBackupFileAsync(backupFile, restoredFile, backupPwd);
        Assert.True(dec.IsSuccess);
        var restoredContent = await File.ReadAllBytesAsync(restoredFile);
        Assert.Equal(originalContent, restoredContent);

        // Clean up unused warning guard
        _ = new SettingsStore(sourcePaths, NullLogger<SettingsStore>.Instance);
        _ = new CorrelationContext();
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
