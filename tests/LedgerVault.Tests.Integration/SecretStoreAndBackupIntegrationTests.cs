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

    [Fact]
    public async Task BackupRestoreService_CreateListRestoreDelete_NoDeadlockAndRoundTripsReceipts()
    {
        const string vaultId = "bkp-roundtrip-vault";
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        var correlation = new CorrelationContext();
        using var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var migrationRunner = new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance);
        var seedRunner = new SeedRunner(factory, NullLogger<SeedRunner>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, correlation, factory, migrationRunner, seedRunner, auditLog, NullLogger<DatabaseBootstrapper>.Instance);
        var crypto = new VaultCryptoService(paths, auditLog, NullLogger<VaultCryptoService>.Instance, VaultCryptoService.MinKdfIterations);
        var backupSvc = new BackupRestoreService(factory, crypto, paths, auditLog, NullLogger<BackupRestoreService>.Instance);

        var boot = await bootstrapper.BootstrapAsync(vaultId);
        Assert.True(boot.IsSuccess);

        // Seed a fake encrypted receipt file to verify v2 ZIP packaging
        var receiptsDir = Path.Combine(paths.GetVaultDirectory(vaultId), "receipts", "2026", "12");
        Directory.CreateDirectory(receiptsDir);
        var receiptPath = Path.Combine(receiptsDir, "sample.lvrcpt");
        var receiptBytes = Encoding.UTF8.GetBytes("encrypted-receipt-payload");
        await File.WriteAllBytesAsync(receiptPath, receiptBytes);

        var backupDir = paths.GetVaultBackupsDirectory(vaultId);
        Directory.CreateDirectory(backupDir);
        var backupFile = Path.Combine(backupDir, "test_v2.lvbackup");
        const string backupPwd = "StrongBackupPass#2026";

        // Timeout ensures any WriteGate deadlock fails fast instead of hanging CI.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var createRes = await backupSvc.CreateEncryptedBackupAsync(vaultId, backupFile, backupPwd, cts.Token);
        Assert.True(createRes.IsSuccess);
        Assert.True(File.Exists(backupFile));

        var listRes = await backupSvc.ListBackupsAsync(vaultId, cts.Token);
        Assert.True(listRes.IsSuccess);
        Assert.Contains(listRes.Value!, b => string.Equals(b.FilePath, backupFile, StringComparison.OrdinalIgnoreCase));

        // Remove receipt and restore backup -> receipt must return intact
        File.Delete(receiptPath);
        Assert.False(File.Exists(receiptPath));

        var restoreRes = await backupSvc.RestoreEncryptedBackupAsync(vaultId, backupFile, backupPwd, cts.Token);
        Assert.True(restoreRes.IsSuccess);
        Assert.True(File.Exists(receiptPath));
        Assert.Equal(receiptBytes, await File.ReadAllBytesAsync(receiptPath));

        // Delete backup cleanly
        var delRes = await backupSvc.DeleteBackupAsync(vaultId, backupFile, cts.Token);
        Assert.True(delRes.IsSuccess);
        Assert.False(File.Exists(backupFile));
    }

    [Fact]
    public async Task BackupV2_CrossMachineRestore_ReWrapsVmkAndOpensSqlCipherOnFreshVault()
    {
        var machineARoot = Path.Combine(_tempRoot, "pcA");
        var machineBRoot = Path.Combine(_tempRoot, "pcB");
        var pathsA = new AppPaths(machineARoot);
        var pathsB = new AppPaths(machineBRoot);

        var keyStoreA = new DpapiKeyStore(pathsA, NullLogger<DpapiKeyStore>.Instance);
        using var settingsA = new SettingsStore(pathsA, NullLogger<SettingsStore>.Instance);
        using var factoryA = new SqliteConnectionFactory(pathsA, keyStoreA, NullLogger<SqliteConnectionFactory>.Instance);
        var auditA = new AuditLogService(factoryA, NullLogger<AuditLogService>.Instance);
        var bootA = new DatabaseBootstrapper(
            pathsA, settingsA, new CorrelationContext(), factoryA,
            new MigrationRunner(factoryA, pathsA, NullLogger<MigrationRunner>.Instance),
            new SeedRunner(factoryA, NullLogger<SeedRunner>.Instance),
            auditA, NullLogger<DatabaseBootstrapper>.Instance);
        var cryptoA = new VaultCryptoService(pathsA, auditA, NullLogger<VaultCryptoService>.Instance, VaultCryptoService.MinKdfIterations);
        var guardA = new FileSystemGuard(new SafePathValidator(), NullLogger<FileSystemGuard>.Instance);
        var backupSvcA = new BackupRestoreService(factoryA, cryptoA, pathsA, auditA, NullLogger<BackupRestoreService>.Instance, keyStoreA, guardA);

        Assert.True((await bootA.BootstrapAsync("vault-src")).IsSuccess);
        var backupFile = Path.Combine(machineARoot, "portable_v2.lvbackup");
        const string pwd = "PortableMachinePass#2026";
        Assert.True((await backupSvcA.CreateEncryptedBackupAsync("vault-src", backupFile, pwd)).IsSuccess);

        // Machine B has a brand-new AppPaths and different vaultId with no existing DPAPI key
        var keyStoreB = new DpapiKeyStore(pathsB, NullLogger<DpapiKeyStore>.Instance);
        using var factoryB = new SqliteConnectionFactory(pathsB, keyStoreB, NullLogger<SqliteConnectionFactory>.Instance);
        var auditB = new AuditLogService(factoryB, NullLogger<AuditLogService>.Instance);
        var cryptoB = new VaultCryptoService(pathsB, auditB, NullLogger<VaultCryptoService>.Instance, VaultCryptoService.MinKdfIterations);
        var guardB = new FileSystemGuard(new SafePathValidator(), NullLogger<FileSystemGuard>.Instance);
        var backupSvcB = new BackupRestoreService(factoryB, cryptoB, pathsB, auditB, NullLogger<BackupRestoreService>.Instance, keyStoreB, guardB);

        var restoreRes = await backupSvcB.RestoreEncryptedBackupAsync("vault-dst", backupFile, pwd);
        Assert.True(restoreRes.IsSuccess);

        // Verify restored SQLCipher DB opens cleanly on Machine B using the re-wrapped VMK
        var openRes = await factoryB.OpenVaultConnectionAsync("vault-dst");
        Assert.True(openRes.IsSuccess);
        await using var conn = openRes.Value!;
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM categories;";
        var catCount = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        Assert.True(catCount > 0);
    }

    [Fact]
    public async Task RecoveryKeyUnlock_AfterDpapiKeyLoss_ReWrapsVmkAndRestoresDbAccess()
    {
        const string vaultId = "recovery-rewrap-vault";
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        using var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        using var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var audit = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var boot = new DatabaseBootstrapper(
            paths, settings, new CorrelationContext(), factory,
            new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance),
            new SeedRunner(factory, NullLogger<SeedRunner>.Instance),
            audit, NullLogger<DatabaseBootstrapper>.Instance);
        var crypto = new VaultCryptoService(paths, audit, NullLogger<VaultCryptoService>.Instance, VaultCryptoService.MinKdfIterations);
        var secretStore = new DpapiSecretStorePort(paths, new SafePathValidator(), NullLogger<DpapiSecretStorePort>.Instance);
        var appLock = new AppLockService(secretStore, crypto, audit, paths, NullLogger<AppLockService>.Instance, AppLockService.MinIterations, keyStore);

        Assert.True((await boot.BootstrapAsync(vaultId)).IsSuccess);
        var vmk = await keyStore.GetOrCreateVaultKeyAsync(vaultId);
        Assert.True(vmk.IsSuccess);
        var env = await crypto.CreateRecoveryEnvelopeAsync(vaultId, vmk.Value!);
        Assert.True(env.IsSuccess);

        // Simulate DPAPI key loss
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(paths.GetVaultKeyPath(vaultId));
        Assert.False(File.Exists(paths.GetVaultKeyPath(vaultId)));

        // Unlock with Recovery Key must re-wrap original VMK into DPAPI
        var unlockRes = await appLock.UnlockWithRecoveryKeyAsync(vaultId, env.Value!.RecoveryKeyFormatted);
        Assert.True(unlockRes.IsSuccess);
        Assert.True(File.Exists(paths.GetVaultKeyPath(vaultId)));

        // SQLCipher DB must open cleanly with the restored VMK
        var openRes = await factory.OpenVaultConnectionAsync(vaultId);
        Assert.True(openRes.IsSuccess);
        await using var conn = openRes.Value!;
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM categories;";
        Assert.True(Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
