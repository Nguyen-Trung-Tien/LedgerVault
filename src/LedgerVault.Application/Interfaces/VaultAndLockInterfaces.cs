using LedgerVault.Application.Common;

namespace LedgerVault.Application.Interfaces;

public sealed record VaultSummary(
    string Id,
    string Name,
    string BaseCurrency,
    int BaseCurrencyExponent,
    bool HasRecoveryEnvelope,
    bool HasPinConfigured,
    string CreatedAtUtc,
    string UpdatedAtUtc);

public sealed record CreateVaultRequest(
    string Name,
    string BaseCurrency = "VND",
    string? InitialPin = null);

public sealed record CreateVaultResult(
    VaultSummary Vault,
    string RecoveryKeyFormatted);

public sealed record AppLockState(
    string ActiveVaultId,
    bool IsLocked,
    bool HasPinConfigured,
    int FailedAttempts,
    DateTimeOffset? LockedOutUntilUtc,
    int RemainingLockoutSeconds);

public interface IVaultService
{
    event EventHandler<string>? ActiveVaultChanged;

    string ActiveVaultId { get; }

    Task<Result<IReadOnlyList<VaultSummary>>> ListVaultsAsync(CancellationToken ct = default);

    Task<Result<CreateVaultResult>> CreateVaultAsync(
        CreateVaultRequest request,
        CancellationToken ct = default);

    Task<Result<VaultSummary>> RenameVaultAsync(
        string vaultId,
        string newName,
        CancellationToken ct = default);

    Task<Result<VaultSummary>> SwitchVaultAsync(
        string vaultId,
        CancellationToken ct = default);

    Task<Result<Unit>> DeleteVaultAsync(
        string vaultId,
        CancellationToken ct = default);
}

public interface IAppLockService
{
    event EventHandler<AppLockState>? LockStateChanged;

    bool IsLocked { get; }

    Task<AppLockState> GetStateAsync(string vaultId, CancellationToken ct = default);

    Task<Result<Unit>> SetPinAsync(
        string vaultId,
        string newPin,
        string? currentPin = null,
        CancellationToken ct = default);

    Task<Result<Unit>> RemovePinAsync(
        string vaultId,
        string currentPin,
        CancellationToken ct = default);

    Task<Result<Unit>> VerifyPinAndUnlockAsync(
        string vaultId,
        string pin,
        CancellationToken ct = default);

    Task<Result<Unit>> VerifyPinOnlyAsync(
        string vaultId,
        string pin,
        CancellationToken ct = default);

    Task<Result<Unit>> UnlockWithRecoveryKeyAsync(
        string vaultId,
        string recoveryKey,
        CancellationToken ct = default);

    Task<Result<Unit>> TryUnlockWithWindowsHelloAsync(
        string vaultId,
        CancellationToken ct = default);

    Task LockAsync(string vaultId, CancellationToken ct = default);
}
