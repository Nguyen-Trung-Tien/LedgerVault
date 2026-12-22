using System.Security.Cryptography;
using System.Text;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Security;

public sealed class DpapiKeyStore(
    IAppPaths appPaths,
    ILogger<DpapiKeyStore> logger) : IKeyStore
{
    private const int KeyLengthBytes = 32;

    public async Task<Result<byte[]>> GetOrCreateVaultKeyAsync(string vaultId, CancellationToken ct = default)
    {
        try
        {
            var vaultDir = appPaths.GetVaultDirectory(vaultId);
            Directory.CreateDirectory(vaultDir);

            var keyPath = appPaths.GetVaultKeyPath(vaultId);
            var entropy = Encoding.UTF8.GetBytes($"LedgerVault.VMK.v1::{vaultId}");

            if (File.Exists(keyPath))
            {
                var protectedBytes = await File.ReadAllBytesAsync(keyPath, ct).ConfigureAwait(false);
                var unprotected = ProtectedData.Unprotect(protectedBytes, entropy, DataProtectionScope.CurrentUser);
                if (unprotected.Length != KeyLengthBytes)
                {
                    CryptographicOperations.ZeroMemory(unprotected);
                    logger.LogError("Vault key file has invalid length for vault {VaultId}.", vaultId);
                    return Result<byte[]>.Fail(ErrorCodes.CryptoKeyUnavailable, ErrorI18nKeys.CryptoKeyUnavailable);
                }

                return Result<byte[]>.Ok(unprotected);
            }

            var newKey = RandomNumberGenerator.GetBytes(KeyLengthBytes);
            var encrypted = ProtectedData.Protect(newKey, entropy, DataProtectionScope.CurrentUser);

            var tmpPath = keyPath + ".tmp";
            await File.WriteAllBytesAsync(tmpPath, encrypted, ct).ConfigureAwait(false);
            File.Move(tmpPath, keyPath, overwrite: true);

            logger.LogInformation("Generated and protected new 256-bit vault key for vault {VaultId}.", vaultId);
            return Result<byte[]>.Ok(newKey);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (CryptographicException ex)
        {
            logger.LogError(ex, "DPAPI cryptographic failure while accessing key for vault {VaultId}.", vaultId);
            return Result<byte[]>.Fail(ErrorCodes.CryptoKeyUnavailable, ErrorI18nKeys.CryptoKeyUnavailable);
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogError(ex, "Access denied while reading or writing vault key for vault {VaultId}.", vaultId);
            return Result<byte[]>.Fail(ErrorCodes.OsPermDenied, ErrorI18nKeys.OsPermDenied);
        }
    }
}
