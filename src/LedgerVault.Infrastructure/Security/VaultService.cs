using System.Security.Cryptography;
using System.Text.Json;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Primitives;
using LedgerVault.Infrastructure.Database;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Security;

/// <summary>
/// Manages isolated Multi-Vault instances (each with its own SQLCipher DB, VMK, base currency,
/// Recovery Key envelope, and PIN state).
/// </summary>
public sealed class VaultService(
    IAppPaths appPaths,
    ISettingsService settingsService,
    IKeyStore keyStore,
    ISecretStorePort secretStore,
    IDatabaseBootstrapper bootstrapper,
    ISqliteConnectionFactory connectionFactory,
    IVaultCryptoService vaultCrypto,
    IAppLockService appLockService,
    IAuditLogService auditLogService,
    ILogger<VaultService> logger) : IVaultService, IDisposable
{
    private const string DefaultVaultId = "default";
    private readonly SemaphoreSlim _registryGate = new(1, 1);
    private string _activeVaultId = DefaultVaultId;
    private int _activeVaultInitialized;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public event EventHandler<string>? ActiveVaultChanged;

    public string ActiveVaultId => Volatile.Read(ref _activeVaultId);

    public async Task<Result<IReadOnlyList<VaultSummary>>> ListVaultsAsync(CancellationToken ct = default)
    {
        await _registryGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var entries = await LoadRegistryAsync(ct).ConfigureAwait(false);
            var summaries = new List<VaultSummary>(entries.Count);

            foreach (var entry in entries)
            {
                var envelopePath = Path.Combine(
                    appPaths.GetVaultDirectory(entry.Id),
                    VaultCryptoService.RecoveryEnvelopeFileName);
                var hasPin = await secretStore.ExistsAsync($"applock::{entry.Id}", "pin.v1", ct).ConfigureAwait(false);

                summaries.Add(new VaultSummary(
                    entry.Id,
                    entry.Name,
                    entry.BaseCurrency,
                    entry.BaseCurrencyExponent,
                    HasRecoveryEnvelope: File.Exists(envelopePath),
                    HasPinConfigured: hasPin,
                    entry.CreatedAtUtc,
                    entry.UpdatedAtUtc));
            }

            if (Interlocked.CompareExchange(ref _activeVaultInitialized, 1, 0) == 0)
            {
                if (!string.IsNullOrWhiteSpace(settingsService.Current.LastVaultId) &&
                    entries.Any(e => string.Equals(e.Id, settingsService.Current.LastVaultId, StringComparison.Ordinal)))
                {
                    Volatile.Write(ref _activeVaultId, settingsService.Current.LastVaultId!);
                }
                else if (entries.Count > 0 &&
                    !entries.Any(e => string.Equals(e.Id, ActiveVaultId, StringComparison.Ordinal)))
                {
                    Volatile.Write(ref _activeVaultId, entries[0].Id);
                }
            }

            return Result<IReadOnlyList<VaultSummary>>.Ok(summaries);
        }
        finally
        {
            _registryGate.Release();
        }
    }

    public async Task<Result<CreateVaultResult>> CreateVaultAsync(
        CreateVaultRequest request,
        CancellationToken ct = default)
    {
        if (Guards.Required(request.Name, "vaultName") is { } nameErr)
        {
            return Result<CreateVaultResult>.Fail(nameErr);
        }

        var normalizedCurrency = string.IsNullOrWhiteSpace(request.BaseCurrency)
            ? "VND"
            : request.BaseCurrency.Trim().ToUpperInvariant();
        if (normalizedCurrency is not ("VND" or "USD"))
        {
            return ErrorCatalog.Fail<CreateVaultResult>(ErrorCodes.ValidationCurrencyMismatch);
        }

        if (!string.IsNullOrEmpty(request.InitialPin) && Guards.Pin(request.InitialPin) is { } pinErr)
        {
            return Result<CreateVaultResult>.Fail(pinErr);
        }

        var trimmedName = request.Name.Trim();
        var exponent = normalizedCurrency == "USD" ? 2 : 0;

        await _registryGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var entries = await LoadRegistryAsync(ct).ConfigureAwait(false);
            if (entries.Any(e => string.Equals(e.Name, trimmedName, StringComparison.OrdinalIgnoreCase)))
            {
                return ErrorCatalog.Fail<CreateVaultResult>(ErrorCodes.ConflictDuplicateName);
            }

            var vaultId = $"v-{EntityId.New()[..12]}";
            var now = DateTimeOffset.UtcNow.ToString("O");
            var createdVaultDir = appPaths.GetVaultDirectory(vaultId);

            try
            {
                // 1. Bootstrap SQLCipher DB + migrations + seed
                var boot = await bootstrapper.BootstrapAsync(vaultId, ct).ConfigureAwait(false);
                if (!boot.IsSuccess)
                {
                    await CleanupFailedVaultCreationAsync(vaultId, createdVaultDir, ct).ConfigureAwait(false);
                    return Result<CreateVaultResult>.Fail(boot.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                }

                // 2. Update vault_metadata inside DB with selected name & base currency
                await UpdateVaultMetadataAsync(vaultId, trimmedName, normalizedCurrency, exponent, now, ct)
                    .ConfigureAwait(false);

                // 3. Create independent Recovery Key envelope
                var keyResult = await keyStore.GetOrCreateVaultKeyAsync(vaultId, ct).ConfigureAwait(false);
                if (!keyResult.IsSuccess || keyResult.Value is null)
                {
                    await CleanupFailedVaultCreationAsync(vaultId, createdVaultDir, ct).ConfigureAwait(false);
                    return Result<CreateVaultResult>.Fail(keyResult.Error ?? ErrorCatalog.Create(ErrorCodes.CryptoKeyUnavailable));
                }

                string recoveryKeyFormatted;
                try
                {
                    var envResult = await vaultCrypto.CreateRecoveryEnvelopeAsync(vaultId, keyResult.Value, ct)
                        .ConfigureAwait(false);
                    if (!envResult.IsSuccess || envResult.Value is null)
                    {
                        await CleanupFailedVaultCreationAsync(vaultId, createdVaultDir, ct).ConfigureAwait(false);
                        return Result<CreateVaultResult>.Fail(envResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                    }

                    recoveryKeyFormatted = envResult.Value.RecoveryKeyFormatted;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(keyResult.Value);
                }

                // 4. Optional initial PIN
                var hasPin = false;
                if (!string.IsNullOrEmpty(request.InitialPin))
                {
                    var pinSet = await appLockService.SetPinAsync(vaultId, request.InitialPin, currentPin: null, ct)
                        .ConfigureAwait(false);
                    if (!pinSet.IsSuccess)
                    {
                        await CleanupFailedVaultCreationAsync(vaultId, createdVaultDir, ct).ConfigureAwait(false);
                        return Result<CreateVaultResult>.Fail(pinSet.Error ?? ErrorCatalog.Create(ErrorCodes.CryptoInvalidPin));
                    }

                    hasPin = true;
                }

                // 5. Save registry + audit
                var entry = new VaultRegistryEntry(vaultId, trimmedName, normalizedCurrency, exponent, now, now);
                entries.Add(entry);
                await SaveRegistryAsync(entries, ct).ConfigureAwait(false);

                _ = await auditLogService.AppendAsync(
                    vaultId,
                    AuditEventCodes.VaultCreated,
                    "vault",
                    vaultId,
                    $"{{\"baseCurrency\":\"{normalizedCurrency}\"}}",
                    ct).ConfigureAwait(false);

                var summary = new VaultSummary(
                    vaultId,
                    trimmedName,
                    normalizedCurrency,
                    exponent,
                    HasRecoveryEnvelope: true,
                    HasPinConfigured: hasPin,
                    now,
                    now);

                logger.LogInformation("Created new isolated vault {VaultId} ({Currency}).", vaultId, normalizedCurrency);
                return Result<CreateVaultResult>.Ok(new CreateVaultResult(summary, recoveryKeyFormatted));
            }
            catch
            {
                await CleanupFailedVaultCreationAsync(vaultId, createdVaultDir, CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _registryGate.Release();
        }
    }

    public async Task<Result<VaultSummary>> RenameVaultAsync(
        string vaultId,
        string newName,
        CancellationToken ct = default)
    {
        if (Guards.Required(vaultId, "vaultId") is { } vErr)
        {
            return Result<VaultSummary>.Fail(vErr);
        }

        if (Guards.Required(newName, "vaultName") is { } nErr)
        {
            return Result<VaultSummary>.Fail(nErr);
        }

        var trimmed = newName.Trim();
        await _registryGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var entries = await LoadRegistryAsync(ct).ConfigureAwait(false);
            var index = entries.FindIndex(e => string.Equals(e.Id, vaultId, StringComparison.Ordinal));
            if (index < 0)
            {
                return ErrorCatalog.Fail<VaultSummary>(ErrorCodes.IoFileNotFound);
            }

            if (entries.Any(e => !string.Equals(e.Id, vaultId, StringComparison.Ordinal)
                && string.Equals(e.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                return ErrorCatalog.Fail<VaultSummary>(ErrorCodes.ConflictDuplicateName);
            }

            var now = DateTimeOffset.UtcNow.ToString("O");
            var updated = entries[index] with { Name = trimmed, UpdatedAtUtc = now };
            entries[index] = updated;
            await SaveRegistryAsync(entries, ct).ConfigureAwait(false);

            if (File.Exists(appPaths.GetVaultDatabasePath(vaultId)))
            {
                await UpdateVaultMetadataAsync(
                    vaultId,
                    trimmed,
                    updated.BaseCurrency,
                    updated.BaseCurrencyExponent,
                    now,
                    ct).ConfigureAwait(false);
            }

            var envelopePath = Path.Combine(appPaths.GetVaultDirectory(vaultId), VaultCryptoService.RecoveryEnvelopeFileName);
            var hasPin = await secretStore.ExistsAsync($"applock::{vaultId}", "pin.v1", ct).ConfigureAwait(false);

            return Result<VaultSummary>.Ok(new VaultSummary(
                updated.Id,
                updated.Name,
                updated.BaseCurrency,
                updated.BaseCurrencyExponent,
                File.Exists(envelopePath),
                hasPin,
                updated.CreatedAtUtc,
                updated.UpdatedAtUtc));
        }
        finally
        {
            _registryGate.Release();
        }
    }

    public async Task<Result<VaultSummary>> SwitchVaultAsync(string vaultId, CancellationToken ct = default)
    {
        if (Guards.Required(vaultId, "vaultId") is { } vErr)
        {
            return Result<VaultSummary>.Fail(vErr);
        }

        var listRes = await ListVaultsAsync(ct).ConfigureAwait(false);
        if (!listRes.IsSuccess || listRes.Value is null)
        {
            return Result<VaultSummary>.Fail(listRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        var target = listRes.Value.FirstOrDefault(v => string.Equals(v.Id, vaultId, StringComparison.Ordinal));
        if (target is null)
        {
            return ErrorCatalog.Fail<VaultSummary>(ErrorCodes.IoFileNotFound);
        }

        Volatile.Write(ref _activeVaultId, vaultId);
        Interlocked.Exchange(ref _activeVaultInitialized, 1);
        var updatedSettings = settingsService.Current with { LastVaultId = vaultId };
        _ = await settingsService.SaveAsync(updatedSettings, ct).ConfigureAwait(false);

        ActiveVaultChanged?.Invoke(this, vaultId);
        return Result<VaultSummary>.Ok(target);
    }

    public async Task<Result<Unit>> DeleteVaultAsync(string vaultId, CancellationToken ct = default)
    {
        if (Guards.Required(vaultId, "vaultId") is { } vErr)
        {
            return Result<Unit>.Fail(vErr);
        }

        await _registryGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var entries = await LoadRegistryAsync(ct).ConfigureAwait(false);
            var target = entries.FirstOrDefault(e => string.Equals(e.Id, vaultId, StringComparison.Ordinal));
            if (target is null)
            {
                return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileNotFound);
            }

            if (entries.Count <= 1)
            {
                return ErrorCatalog.Fail<Unit>(ErrorCodes.ValidationRequired);
            }

            entries.Remove(target);
            await SaveRegistryAsync(entries, ct).ConfigureAwait(false);

            _ = await secretStore.DeleteSecretAsync($"applock::{vaultId}", "pin.v1", ct).ConfigureAwait(false);
            _ = await secretStore.DeleteSecretAsync($"applock::{vaultId}", "pin.lockout.v1", ct).ConfigureAwait(false);

            // Checkpoint WAL and clear SQLite pools before removing vault files from disk.
            await CheckpointAndCloseVaultAsync(vaultId, ct).ConfigureAwait(false);

            var vaultDir = appPaths.GetVaultDirectory(vaultId);
            await DeleteDirectoryWithRetryAsync(vaultDir, ct).ConfigureAwait(false);

            if (string.Equals(ActiveVaultId, vaultId, StringComparison.Ordinal))
            {
                var fallbackId = entries[0].Id;
                Volatile.Write(ref _activeVaultId, fallbackId);
                var updatedSettings = settingsService.Current with { LastVaultId = fallbackId };
                _ = await settingsService.SaveAsync(updatedSettings, ct).ConfigureAwait(false);
                ActiveVaultChanged?.Invoke(this, fallbackId);
            }

            return Result<Unit>.Ok(Unit.Value);
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "IO failure deleting vault {VaultId}.", vaultId);
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileLocked, isRetryable: true);
        }
        finally
        {
            _registryGate.Release();
        }
    }

    private async Task CleanupFailedVaultCreationAsync(string vaultId, string vaultDir, CancellationToken ct)
    {
        try
        {
            _ = await secretStore.DeleteSecretAsync($"applock::{vaultId}", "pin.v1", ct).ConfigureAwait(false);
            _ = await secretStore.DeleteSecretAsync($"applock::{vaultId}", "pin.lockout.v1", ct).ConfigureAwait(false);
            await CheckpointAndCloseVaultAsync(vaultId, ct).ConfigureAwait(false);
            await DeleteDirectoryWithRetryAsync(vaultDir, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Best-effort cleanup failed for incomplete vault {VaultId}.", vaultId);
        }
    }

    private static async Task DeleteDirectoryWithRetryAsync(string directoryPath, CancellationToken ct)
    {
        if (!Directory.Exists(directoryPath))
        {
            return;
        }

        const int maxAttempts = 3;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                Directory.Delete(directoryPath, recursive: true);
                return;
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                await Task.Delay(150 * attempt, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task CheckpointAndCloseVaultAsync(string vaultId, CancellationToken ct)
    {
        if (!File.Exists(appPaths.GetVaultDatabasePath(vaultId)))
        {
            return;
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (connRes.IsSuccess && connRes.Value is not null)
            {
                await using var conn = connRes.Value;
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not checkpoint WAL before deleting vault {VaultId}.", vaultId);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    private async Task UpdateVaultMetadataAsync(
        string vaultId,
        string name,
        string baseCurrency,
        int exponent,
        string updatedAt,
        CancellationToken ct)
    {
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return;
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE vault_metadata
                SET name = @name,
                    base_currency = @currency,
                    base_currency_exponent = @exponent,
                    updated_at = @updated_at;
                """;
            cmd.Parameters.AddWithValue("@name", name);
            cmd.Parameters.AddWithValue("@currency", baseCurrency);
            cmd.Parameters.AddWithValue("@exponent", exponent);
            cmd.Parameters.AddWithValue("@updated_at", updatedAt);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    private string RegistryPath => Path.Combine(appPaths.ConfigDirectory, "vaults.json");

    private async Task<List<VaultRegistryEntry>> LoadRegistryAsync(CancellationToken ct)
    {
        if (File.Exists(RegistryPath))
        {
            var json = await File.ReadAllTextAsync(RegistryPath, ct).ConfigureAwait(false);
            var parsed = JsonSerializer.Deserialize<List<VaultRegistryEntry>>(json, JsonOptions);
            if (parsed is { Count: > 0 })
            {
                return parsed;
            }
        }

        // Seed default vault entry if none exists yet.
        var now = DateTimeOffset.UtcNow.ToString("O");
        var initial = new List<VaultRegistryEntry>
        {
            new(DefaultVaultId, "Default Vault", "VND", 0, now, now)
        };
        await SaveRegistryAsync(initial, ct).ConfigureAwait(false);
        return initial;
    }

    private async Task SaveRegistryAsync(List<VaultRegistryEntry> entries, CancellationToken ct)
    {
        Directory.CreateDirectory(appPaths.ConfigDirectory);
        var temp = RegistryPath + ".tmp";
        var json = JsonSerializer.Serialize(entries, JsonOptions);
        await File.WriteAllTextAsync(temp, json, ct).ConfigureAwait(false);
        File.Move(temp, RegistryPath, overwrite: true);
    }

    public void Dispose()
    {
        _registryGate.Dispose();
    }

    private sealed record VaultRegistryEntry(
        string Id,
        string Name,
        string BaseCurrency,
        int BaseCurrencyExponent,
        string CreatedAtUtc,
        string UpdatedAtUtc);
}
