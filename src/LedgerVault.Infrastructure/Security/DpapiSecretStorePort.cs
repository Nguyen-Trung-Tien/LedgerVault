using System.Security.Cryptography;
using System.Text;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Security;

/// <summary>
/// Windows DPAPI-backed SecretStorePort (DataProtectionScope.CurrentUser).
/// Stores opaque encrypted blobs under %LOCALAPPDATA%\LedgerVault\vaults\...\secrets or config\secrets.
/// Zero plaintext secrets are ever persisted or logged.
/// </summary>
public sealed class DpapiSecretStorePort(
    IAppPaths appPaths,
    ISafePathValidator safePathValidator,
    ILogger<DpapiSecretStorePort> logger) : ISecretStorePort
{
    public async Task<Result<Unit>> StoreSecretAsync(
        string scope,
        string secretName,
        ReadOnlyMemory<byte> secretBytes,
        CancellationToken ct = default)
    {
        if (GuardsHelper.InvalidIdentifier(scope) || GuardsHelper.InvalidIdentifier(secretName))
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.ValidationRequired);
        }

        if (secretBytes.IsEmpty)
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.ValidationRequired);
        }

        var pathResult = ResolveSecretPath(scope, secretName);
        if (!pathResult.IsSuccess || pathResult.Value is null)
        {
            return Result<Unit>.Fail(pathResult.Error ?? ErrorCatalog.Create(ErrorCodes.IoPathTraversal));
        }

        var secretPath = pathResult.Value;
        var tempPath = secretPath + ".tmp";
        var plainCopy = secretBytes.ToArray();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(secretPath)!);
            var entropy = BuildEntropy(scope, secretName);
            var protectedBytes = ProtectedData.Protect(plainCopy, entropy, DataProtectionScope.CurrentUser);

            await File.WriteAllBytesAsync(tempPath, protectedBytes, ct).ConfigureAwait(false);
            File.Move(tempPath, secretPath, overwrite: true);

            logger.LogInformation("Stored DPAPI-protected secret for scope {Scope}.", scope);
            return Result<Unit>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            throw;
        }
        catch (CryptographicException ex)
        {
            TryDeleteFile(tempPath);
            logger.LogError(ex, "DPAPI protect failed for scope {Scope}.", scope);
            return ErrorCatalog.Fail<Unit>(ErrorCodes.CryptoKeyUnavailable);
        }
        catch (UnauthorizedAccessException ex)
        {
            TryDeleteFile(tempPath);
            logger.LogError(ex, "Access denied storing secret for scope {Scope}.", scope);
            return ErrorCatalog.Fail<Unit>(ErrorCodes.OsPermDenied);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainCopy);
        }
    }

    public async Task<Result<byte[]>> RetrieveSecretAsync(
        string scope,
        string secretName,
        CancellationToken ct = default)
    {
        if (GuardsHelper.InvalidIdentifier(scope) || GuardsHelper.InvalidIdentifier(secretName))
        {
            return ErrorCatalog.Fail<byte[]>(ErrorCodes.ValidationRequired);
        }

        var pathResult = ResolveSecretPath(scope, secretName);
        if (!pathResult.IsSuccess || pathResult.Value is null)
        {
            return Result<byte[]>.Fail(pathResult.Error ?? ErrorCatalog.Create(ErrorCodes.IoPathTraversal));
        }

        var secretPath = pathResult.Value;
        if (!File.Exists(secretPath))
        {
            return ErrorCatalog.Fail<byte[]>(ErrorCodes.CryptoKeyUnavailable);
        }

        try
        {
            var protectedBytes = await File.ReadAllBytesAsync(secretPath, ct).ConfigureAwait(false);
            var entropy = BuildEntropy(scope, secretName);
            var unprotected = ProtectedData.Unprotect(protectedBytes, entropy, DataProtectionScope.CurrentUser);
            return Result<byte[]>.Ok(unprotected);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (CryptographicException ex)
        {
            logger.LogError(ex, "DPAPI unprotect failed for scope {Scope}.", scope);
            return ErrorCatalog.Fail<byte[]>(ErrorCodes.CryptoKeyUnavailable);
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogError(ex, "Access denied reading secret for scope {Scope}.", scope);
            return ErrorCatalog.Fail<byte[]>(ErrorCodes.OsPermDenied);
        }
    }

    public Task<bool> ExistsAsync(string scope, string secretName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (GuardsHelper.InvalidIdentifier(scope) || GuardsHelper.InvalidIdentifier(secretName))
        {
            return Task.FromResult(false);
        }

        var pathResult = ResolveSecretPath(scope, secretName);
        return Task.FromResult(pathResult.IsSuccess && pathResult.Value is not null && File.Exists(pathResult.Value));
    }

    public Task<Result<Unit>> DeleteSecretAsync(string scope, string secretName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (GuardsHelper.InvalidIdentifier(scope) || GuardsHelper.InvalidIdentifier(secretName))
        {
            return Task.FromResult(ErrorCatalog.Fail<Unit>(ErrorCodes.ValidationRequired));
        }

        var pathResult = ResolveSecretPath(scope, secretName);
        if (!pathResult.IsSuccess || pathResult.Value is null)
        {
            return Task.FromResult(Result<Unit>.Fail(pathResult.Error ?? ErrorCatalog.Create(ErrorCodes.IoPathTraversal)));
        }

        try
        {
            if (File.Exists(pathResult.Value))
            {
                File.Delete(pathResult.Value);
                logger.LogInformation("Deleted DPAPI-protected secret for scope {Scope}.", scope);
            }

            return Task.FromResult(Result<Unit>.Ok(Unit.Value));
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogError(ex, "Access denied deleting secret for scope {Scope}.", scope);
            return Task.FromResult(ErrorCatalog.Fail<Unit>(ErrorCodes.OsPermDenied));
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "IO failure deleting secret for scope {Scope}.", scope);
            return Task.FromResult(ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileLocked, isRetryable: true));
        }
    }

    private Result<string> ResolveSecretPath(string scope, string secretName)
    {
        var secretsRoot = Path.Combine(appPaths.BaseDirectory, "secrets");
        var hashedScope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)))[..16];
        var hashedName = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secretName)))[..24];
        var candidate = Path.Combine(secretsRoot, hashedScope, $"{hashedName}.dpapi");
        return safePathValidator.ValidateUnderRoot(candidate, secretsRoot, [".dpapi"]);
    }

    private static byte[] BuildEntropy(string scope, string secretName) =>
        Encoding.UTF8.GetBytes($"LedgerVault.SecretStore.v1::{scope}::{secretName}");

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

    private static class GuardsHelper
    {
        public static bool InvalidIdentifier(string value) =>
            string.IsNullOrWhiteSpace(value) || value.Contains('\0', StringComparison.Ordinal);
    }
}
