using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Integration;

public sealed class Slice1VaultAndLockTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_slice1_{Guid.NewGuid():N}");

    [Fact]
    public async Task MultiVault_Create_Switch_Rename_Delete_IsolatesBaseCurrency()
    {
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        var secretStore = new DpapiSecretStorePort(paths, new SafePathValidator(), NullLogger<DpapiSecretStorePort>.Instance);
        var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        var correlation = new CorrelationContext();
        using var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var migrationRunner = new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance);
        var seedRunner = new SeedRunner(factory, NullLogger<SeedRunner>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, correlation, factory, migrationRunner, seedRunner, auditLog, NullLogger<DatabaseBootstrapper>.Instance);
        var crypto = new VaultCryptoService(
            paths, auditLog, NullLogger<VaultCryptoService>.Instance, VaultCryptoService.MinKdfIterations);
        var appLock = new AppLockService(
            secretStore, crypto, auditLog, paths, NullLogger<AppLockService>.Instance, AppLockService.MinIterations);
        var vaultService = new VaultService(
            paths, settings, keyStore, secretStore, bootstrapper, factory, crypto, appLock, auditLog, NullLogger<VaultService>.Instance);

        // Create VND vault with PIN
        var vndRes = await vaultService.CreateVaultAsync(new CreateVaultRequest("Personal VND", "VND", "123456"));
        Assert.True(vndRes.IsSuccess);
        Assert.Equal("VND", vndRes.Value!.Vault.BaseCurrency);
        Assert.Equal(0, vndRes.Value.Vault.BaseCurrencyExponent);
        Assert.True(vndRes.Value.Vault.HasRecoveryEnvelope);
        Assert.True(vndRes.Value.Vault.HasPinConfigured);
        Assert.True(crypto.ValidateRecoveryKeyFormat(vndRes.Value.RecoveryKeyFormatted));

        // Duplicate name rejected
        var dup = await vaultService.CreateVaultAsync(new CreateVaultRequest("personal vnd", "USD"));
        Assert.False(dup.IsSuccess);
        Assert.Equal(ErrorCodes.ConflictDuplicateName, dup.Error?.Code);

        // Create isolated USD vault
        var usdRes = await vaultService.CreateVaultAsync(new CreateVaultRequest("Travel USD", "USD"));
        Assert.True(usdRes.IsSuccess);
        Assert.Equal("USD", usdRes.Value!.Vault.BaseCurrency);
        Assert.Equal(2, usdRes.Value.Vault.BaseCurrencyExponent);

        // Switch & rename
        var switched = await vaultService.SwitchVaultAsync(usdRes.Value.Vault.Id);
        Assert.True(switched.IsSuccess);
        Assert.Equal(usdRes.Value.Vault.Id, vaultService.ActiveVaultId);

        var renamed = await vaultService.RenameVaultAsync(usdRes.Value.Vault.Id, "Global USD");
        Assert.True(renamed.IsSuccess);
        Assert.Equal("Global USD", renamed.Value!.Name);

        // Verify PIN lockout after 5 wrong attempts & Recovery Key clears lockout
        var vndId = vndRes.Value.Vault.Id;
        await appLock.LockAsync(vndId);
        Assert.True(appLock.IsLocked);

        for (var i = 0; i < 4; i++)
        {
            var fail = await appLock.VerifyPinAndUnlockAsync(vndId, "999999");
            Assert.False(fail.IsSuccess);
            Assert.Equal(ErrorCodes.CryptoInvalidPin, fail.Error?.Code);
        }

        var lockedOut = await appLock.VerifyPinAndUnlockAsync(vndId, "999999");
        Assert.False(lockedOut.IsSuccess);
        Assert.Equal(ErrorCodes.CryptoLockedOut, lockedOut.Error?.Code);

        // Unlock with Recovery Key succeeds and clears lockout
        var recovered = await appLock.UnlockWithRecoveryKeyAsync(vndId, vndRes.Value.RecoveryKeyFormatted);
        Assert.True(recovered.IsSuccess);
        Assert.False(appLock.IsLocked);

        // Delete USD vault
        var deleted = await vaultService.DeleteVaultAsync(usdRes.Value.Vault.Id);
        Assert.True(deleted.IsSuccess);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
