using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using Microsoft.Extensions.Logging;
using Windows.Security.Credentials.UI;

namespace LedgerVault.Infrastructure.Security;

/// <summary>
/// Manages App Lock (6-digit PIN hashed with PBKDF2-HMAC-SHA512 stored in DPAPI,
/// progressive backoff after 5 failed attempts, Windows Hello, and Recovery Key unlock).
/// </summary>
public sealed class AppLockService(
    ISecretStorePort secretStore,
    IVaultCryptoService vaultCrypto,
    IAuditLogService auditLogService,
    IAppPaths appPaths,
    ILogger<AppLockService> logger,
    int pbkdf2Iterations = AppLockService.DefaultIterations,
    IKeyStore? keyStore = null,
    IReceiptVaultService? receiptVaultService = null) : IAppLockService
{
    public const int DefaultIterations = 210_000;
    public const int MinIterations = 10_000;
    private const int SaltSizeBytes = 16;
    private const int HashSizeBytes = 32;
    private const int MaxAttemptsBeforeLockout = 5;
    private const string PinSecretName = "pin.v1";
    private const string LockoutSecretName = "pin.lockout.v1";

    private static readonly int[] LockoutBackoffSeconds = [30, 120, 600, 1800];

    private readonly int _iterations = Math.Max(pbkdf2Iterations, MinIterations);
    private readonly Dictionary<string, LockoutTracker> _trackers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _lockedVaults = new(StringComparer.Ordinal);
    private readonly object _trackerLock = new();
    private string _lastVaultId = "default";

    public event EventHandler<AppLockState>? LockStateChanged;

    public bool IsLocked
    {
        get
        {
            lock (_trackerLock)
            {
                return _lockedVaults.Contains(_lastVaultId);
            }
        }
    }

    public async Task<AppLockState> GetStateAsync(string vaultId, CancellationToken ct = default)
    {
        lock (_trackerLock)
        {
            _lastVaultId = vaultId;
        }
        await EnsureLockoutLoadedAsync(vaultId, ct).ConfigureAwait(false);
        var hasPin = await secretStore.ExistsAsync(BuildScope(vaultId), PinSecretName, ct).ConfigureAwait(false);
        return BuildState(vaultId, hasPin);
    }

    public async Task<Result<Unit>> SetPinAsync(
        string vaultId,
        string newPin,
        string? currentPin = null,
        CancellationToken ct = default)
    {
        if (Guards.Required(vaultId, "vaultId") is { } vaultErr)
        {
            return Result<Unit>.Fail(vaultErr);
        }

        if (Guards.Pin(newPin) is { } pinErr)
        {
            return Result<Unit>.Fail(pinErr);
        }

        var scope = BuildScope(vaultId);
        var hasExistingPin = await secretStore.ExistsAsync(scope, PinSecretName, ct).ConfigureAwait(false);
        if (hasExistingPin)
        {
            if (string.IsNullOrWhiteSpace(currentPin))
            {
                return ErrorCatalog.Fail<Unit>(ErrorCodes.CryptoInvalidPin);
            }

            var verifyResult = await VerifyPinInternalAsync(vaultId, currentPin, unlockOnSuccess: false, ct)
                .ConfigureAwait(false);
            if (!verifyResult.IsSuccess)
            {
                return verifyResult;
            }
        }

        var pinBytes = Encoding.UTF8.GetBytes(newPin);
        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[]? hash = null;
        try
        {
            hash = Rfc2898DeriveBytes.Pbkdf2(pinBytes, salt, _iterations, HashAlgorithmName.SHA512, HashSizeBytes);
            var record = new PinRecord(_iterations, Convert.ToBase64String(salt), Convert.ToBase64String(hash));
            var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(record);
            try
            {
                var storeRes = await secretStore.StoreSecretAsync(scope, PinSecretName, jsonBytes, ct).ConfigureAwait(false);
                if (!storeRes.IsSuccess)
                {
                    return storeRes;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(jsonBytes);
            }

            await ClearLockoutAsync(vaultId, ct).ConfigureAwait(false);
            await TryAuditAsync(vaultId, AuditEventCodes.PinChanged, ct).ConfigureAwait(false);
            NotifyStateChanged(vaultId, hasPin: true);
            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pinBytes);
            if (hash is not null)
            {
                CryptographicOperations.ZeroMemory(hash);
            }
        }
    }

    public async Task<Result<Unit>> RemovePinAsync(
        string vaultId,
        string currentPin,
        CancellationToken ct = default)
    {
        if (Guards.Required(vaultId, "vaultId") is { } vaultErr)
        {
            return Result<Unit>.Fail(vaultErr);
        }

        var scope = BuildScope(vaultId);
        var hasExistingPin = await secretStore.ExistsAsync(scope, PinSecretName, ct).ConfigureAwait(false);
        if (!hasExistingPin)
        {
            return Result<Unit>.Ok(Unit.Value);
        }

        if (string.IsNullOrWhiteSpace(currentPin))
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.CryptoInvalidPin);
        }

        var verifyResult = await VerifyPinInternalAsync(vaultId, currentPin, unlockOnSuccess: false, ct)
            .ConfigureAwait(false);
        if (!verifyResult.IsSuccess)
        {
            return verifyResult;
        }

        var deleteRes = await secretStore.DeleteSecretAsync(scope, PinSecretName, ct).ConfigureAwait(false);
        if (!deleteRes.IsSuccess)
        {
            return deleteRes;
        }

        await ClearLockoutAsync(vaultId, ct).ConfigureAwait(false);
        SetVaultLocked(vaultId, false);
        await TryAuditAsync(vaultId, AuditEventCodes.PinRemoved, ct).ConfigureAwait(false);
        NotifyStateChanged(vaultId, hasPin: false);
        return Result<Unit>.Ok(Unit.Value);
    }

    public async Task<Result<Unit>> VerifyPinAndUnlockAsync(
        string vaultId,
        string pin,
        CancellationToken ct = default) =>
        await VerifyPinInternalAsync(vaultId, pin, unlockOnSuccess: true, ct).ConfigureAwait(false);

    public async Task<Result<Unit>> VerifyPinOnlyAsync(
        string vaultId,
        string pin,
        CancellationToken ct = default) =>
        await VerifyPinInternalAsync(vaultId, pin, unlockOnSuccess: false, ct).ConfigureAwait(false);

    public async Task<Result<Unit>> UnlockWithRecoveryKeyAsync(
        string vaultId,
        string recoveryKey,
        CancellationToken ct = default)
    {
        if (Guards.Required(vaultId, "vaultId") is { } vaultErr)
        {
            return Result<Unit>.Fail(vaultErr);
        }

        var unwrapResult = await vaultCrypto.UnwrapMasterKeyWithRecoveryKeyAsync(vaultId, recoveryKey, ct)
            .ConfigureAwait(false);
        if (!unwrapResult.IsSuccess || unwrapResult.Value is null)
        {
            return Result<Unit>.Fail(unwrapResult.Error ?? ErrorCatalog.Create(ErrorCodes.CryptoInvalidRecoveryKey));
        }

        try
        {
            // Re-wrap unwrapped VMK into local DPAPI key store so SQLCipher & receipts work after DPAPI key loss.
            if (keyStore is not null)
            {
                var saveRes = await keyStore.SaveVaultKeyAsync(vaultId, unwrapResult.Value, ct).ConfigureAwait(false);
                if (!saveRes.IsSuccess)
                {
                    return saveRes;
                }
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(unwrapResult.Value);
        }

        await ClearLockoutAsync(vaultId, ct).ConfigureAwait(false);
        SetVaultLocked(vaultId, false);
        var hasPin = await secretStore.ExistsAsync(BuildScope(vaultId), PinSecretName, ct).ConfigureAwait(false);
        NotifyStateChanged(vaultId, hasPin);
        return Result<Unit>.Ok(Unit.Value);
    }

    public async Task<Result<Unit>> TryUnlockWithWindowsHelloAsync(string vaultId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var availability = await UserConsentVerifier.CheckAvailabilityAsync();
            if (availability != UserConsentVerifierAvailability.Available)
            {
                return ErrorCatalog.Fail<Unit>(ErrorCodes.OsPermHelloUnavailable);
            }

            var verification = await UserConsentVerifier.RequestVerificationAsync("LedgerVault");
            if (verification != UserConsentVerificationResult.Verified)
            {
                return ErrorCatalog.Fail<Unit>(ErrorCodes.CryptoInvalidPin);
            }

            await ClearLockoutAsync(vaultId, ct).ConfigureAwait(false);
            SetVaultLocked(vaultId, false);
            var hasPin = await secretStore.ExistsAsync(BuildScope(vaultId), PinSecretName, ct).ConfigureAwait(false);
            NotifyStateChanged(vaultId, hasPin);
            return Result<Unit>.Ok(Unit.Value);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Windows Hello verification unavailable on this environment.");
            return ErrorCatalog.Fail<Unit>(ErrorCodes.OsPermHelloUnavailable);
        }
    }

    public async Task LockAsync(string vaultId, CancellationToken ct = default)
    {
        SetVaultLocked(vaultId, true);
        receiptVaultService?.ClearMemoryCache();
        await TryAuditAsync(vaultId, AuditEventCodes.VaultLocked, ct).ConfigureAwait(false);
        var hasPin = await secretStore.ExistsAsync(BuildScope(vaultId), PinSecretName, ct).ConfigureAwait(false);
        NotifyStateChanged(vaultId, hasPin);
    }

    private async Task<Result<Unit>> VerifyPinInternalAsync(
        string vaultId,
        string pin,
        bool unlockOnSuccess,
        CancellationToken ct)
    {
        if (Guards.Required(vaultId, "vaultId") is { } vaultErr)
        {
            return Result<Unit>.Fail(vaultErr);
        }

        await EnsureLockoutLoadedAsync(vaultId, ct).ConfigureAwait(false);
        var remaining = GetRemainingLockoutSeconds(vaultId);
        if (remaining > 0)
        {
            return ErrorCatalog.Fail<Unit>(
                ErrorCodes.CryptoLockedOut,
                new Dictionary<string, string> { ["retryAfterSeconds"] = remaining.ToString() });
        }

        if (Guards.Pin(pin) is not null)
        {
            return await RegisterFailureAsync(vaultId, ct).ConfigureAwait(false);
        }

        var scope = BuildScope(vaultId);
        var readRes = await secretStore.RetrieveSecretAsync(scope, PinSecretName, ct).ConfigureAwait(false);
        if (!readRes.IsSuccess || readRes.Value is null)
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.CryptoKeyUnavailable);
        }

        PinRecord? record;
        try
        {
            record = JsonSerializer.Deserialize<PinRecord>(readRes.Value);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(readRes.Value);
        }

        if (record is null || record.Iterations < MinIterations)
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.CryptoKeyUnavailable);
        }

        var pinBytes = Encoding.UTF8.GetBytes(pin);
        var salt = Convert.FromBase64String(record.SaltBase64);
        var expectedHash = Convert.FromBase64String(record.HashBase64);
        byte[]? candidateHash = null;

        try
        {
            candidateHash = Rfc2898DeriveBytes.Pbkdf2(
                pinBytes,
                salt,
                record.Iterations,
                HashAlgorithmName.SHA512,
                expectedHash.Length);

            if (!CryptographicOperations.FixedTimeEquals(candidateHash, expectedHash))
            {
                return await RegisterFailureAsync(vaultId, ct).ConfigureAwait(false);
            }

            await ClearLockoutAsync(vaultId, ct).ConfigureAwait(false);
            if (unlockOnSuccess)
            {
                SetVaultLocked(vaultId, false);
                NotifyStateChanged(vaultId, hasPin: true);
            }

            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pinBytes);
            if (candidateHash is not null)
            {
                CryptographicOperations.ZeroMemory(candidateHash);
            }
        }
    }

    private async Task<Result<Unit>> RegisterFailureAsync(string vaultId, CancellationToken ct)
    {
        int remainingSeconds = 0;
        int failedCount;
        LockoutTracker snapshot;
        lock (_trackerLock)
        {
            if (!_trackers.TryGetValue(vaultId, out var tracker))
            {
                tracker = new LockoutTracker();
                _trackers[vaultId] = tracker;
            }

            tracker.FailedAttempts++;
            failedCount = tracker.FailedAttempts;

            if (tracker.FailedAttempts >= MaxAttemptsBeforeLockout)
            {
                var tier = Math.Min(tracker.LockoutCount, LockoutBackoffSeconds.Length - 1);
                remainingSeconds = LockoutBackoffSeconds[tier];
                tracker.LockedOutUntilUtc = DateTimeOffset.UtcNow.AddSeconds(remainingSeconds);
                tracker.LockedOutUntilMonotonicMs = Environment.TickCount64 + (remainingSeconds * 1000L);
                tracker.LockoutCount++;
            }

            snapshot = new LockoutTracker
            {
                FailedAttempts = tracker.FailedAttempts,
                LockoutCount = tracker.LockoutCount,
                LockedOutUntilUtc = tracker.LockedOutUntilUtc,
                LockedOutUntilMonotonicMs = tracker.LockedOutUntilMonotonicMs
            };
        }

        await PersistLockoutAsync(vaultId, snapshot, ct).ConfigureAwait(false);
        NotifyStateChanged(vaultId, hasPin: true);

        if (remainingSeconds > 0)
        {
            return ErrorCatalog.Fail<Unit>(
                ErrorCodes.CryptoLockedOut,
                new Dictionary<string, string> { ["retryAfterSeconds"] = remainingSeconds.ToString() });
        }

        return ErrorCatalog.Fail<Unit>(
            ErrorCodes.CryptoInvalidPin,
            new Dictionary<string, string>
            {
                ["remainingAttempts"] = Math.Max(0, MaxAttemptsBeforeLockout - failedCount).ToString()
            });
    }

    private void ClearLockout(string vaultId)
    {
        lock (_trackerLock)
        {
            _trackers.Remove(vaultId);
        }
    }

    private async Task ClearLockoutAsync(string vaultId, CancellationToken ct)
    {
        ClearLockout(vaultId);
        try
        {
            await secretStore.DeleteSecretAsync(BuildScope(vaultId), LockoutSecretName, ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore lockout cleanup errors.
        }

        await SyncLockoutIntoPinRecordAsync(vaultId, null, ct).ConfigureAwait(false);
    }

    private async Task EnsureLockoutLoadedAsync(string vaultId, CancellationToken ct)
    {
        lock (_trackerLock)
        {
            if (_trackers.ContainsKey(vaultId))
            {
                return;
            }
        }

        LockoutTracker? fromLockoutFile = null;
        LockoutTracker? fromPinRecord = null;

        try
        {
            var res = await secretStore.RetrieveSecretAsync(BuildScope(vaultId), LockoutSecretName, ct).ConfigureAwait(false);
            if (res.IsSuccess && res.Value is not null)
            {
                try
                {
                    fromLockoutFile = JsonSerializer.Deserialize<LockoutTracker>(res.Value);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(res.Value);
                }
            }
        }
        catch
        {
            // Ignore corrupt/missing lockout metadata.
        }

        // P0-12: Also read lockout state embedded inside pin.v1 so deleting pin.lockout.v1 cannot reset lockout
        try
        {
            var pinRes = await secretStore.RetrieveSecretAsync(BuildScope(vaultId), PinSecretName, ct).ConfigureAwait(false);
            if (pinRes.IsSuccess && pinRes.Value is not null)
            {
                try
                {
                    var pinRecord = JsonSerializer.Deserialize<PinRecord>(pinRes.Value);
                    fromPinRecord = pinRecord?.Lockout;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(pinRes.Value);
                }
            }
        }
        catch
        {
            // Ignore parse issues.
        }

        var merged = MergeLockoutTrackers(fromLockoutFile, fromPinRecord);
        if (merged is not null)
        {
            // Re-anchor monotonic deadline for the current process based on remaining wall-clock time
            if (merged.LockedOutUntilUtc is not null)
            {
                var wallRemMs = (long)Math.Ceiling((merged.LockedOutUntilUtc.Value - DateTimeOffset.UtcNow).TotalMilliseconds);
                if (wallRemMs > 0)
                {
                    merged.LockedOutUntilMonotonicMs = Environment.TickCount64 + wallRemMs;
                }
            }

            lock (_trackerLock)
            {
                _trackers.TryAdd(vaultId, merged);
            }
        }
    }

    private async Task PersistLockoutAsync(string vaultId, LockoutTracker tracker, CancellationToken ct)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(tracker);
            try
            {
                await secretStore.StoreSecretAsync(BuildScope(vaultId), LockoutSecretName, bytes, ct).ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch
        {
            // Do not block PIN flow on lockout persistence failure.
        }

        await SyncLockoutIntoPinRecordAsync(vaultId, tracker, ct).ConfigureAwait(false);
    }

    private async Task SyncLockoutIntoPinRecordAsync(string vaultId, LockoutTracker? tracker, CancellationToken ct)
    {
        try
        {
            var pinRes = await secretStore.RetrieveSecretAsync(BuildScope(vaultId), PinSecretName, ct).ConfigureAwait(false);
            if (!pinRes.IsSuccess || pinRes.Value is null)
            {
                return;
            }

            PinRecord? existing;
            try
            {
                existing = JsonSerializer.Deserialize<PinRecord>(pinRes.Value);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pinRes.Value);
            }

            if (existing is null)
            {
                return;
            }

            var updated = existing with { Lockout = tracker };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(updated);
            try
            {
                await secretStore.StoreSecretAsync(BuildScope(vaultId), PinSecretName, bytes, ct).ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch
        {
            // Best-effort mirror into pin.v1
        }
    }

    private static LockoutTracker? MergeLockoutTrackers(LockoutTracker? a, LockoutTracker? b)
    {
        if (a is null) return b;
        if (b is null) return a;
        var until = a.LockedOutUntilUtc >= b.LockedOutUntilUtc ? a.LockedOutUntilUtc : b.LockedOutUntilUtc;
        return new LockoutTracker
        {
            FailedAttempts = Math.Max(a.FailedAttempts, b.FailedAttempts),
            LockoutCount = Math.Max(a.LockoutCount, b.LockoutCount),
            LockedOutUntilUtc = until
        };
    }

    private int GetRemainingLockoutSeconds(string vaultId)
    {
        lock (_trackerLock)
        {
            if (!_trackers.TryGetValue(vaultId, out var tracker))
            {
                return 0;
            }

            return ComputeRemainingSeconds(tracker);
        }
    }

    private static int ComputeRemainingSeconds(LockoutTracker? tracker)
    {
        if (tracker is null)
        {
            return 0;
        }

        var wallSec = tracker.LockedOutUntilUtc is null
            ? 0
            : Math.Max(0, (int)Math.Ceiling((tracker.LockedOutUntilUtc.Value - DateTimeOffset.UtcNow).TotalSeconds));

        var monoSec = tracker.LockedOutUntilMonotonicMs is null
            ? 0
            : Math.Max(0, (int)Math.Ceiling((tracker.LockedOutUntilMonotonicMs.Value - Environment.TickCount64) / 1000.0));

        // P0-12: Max(wall, monotonic) defeats forward system-clock tampering while process is running
        return Math.Max(wallSec, monoSec);
    }

    private void SetVaultLocked(string vaultId, bool locked)
    {
        lock (_trackerLock)
        {
            _lastVaultId = vaultId;
            if (locked)
            {
                _lockedVaults.Add(vaultId);
            }
            else
            {
                _lockedVaults.Remove(vaultId);
            }
        }
    }

    private AppLockState BuildState(string vaultId, bool hasPin)
    {
        lock (_trackerLock)
        {
            _trackers.TryGetValue(vaultId, out var tracker);
            var remaining = ComputeRemainingSeconds(tracker);
            var until = remaining > 0
                ? (tracker?.LockedOutUntilUtc ?? DateTimeOffset.UtcNow.AddSeconds(remaining))
                : (DateTimeOffset?)null;

            return new AppLockState(
                ActiveVaultId: vaultId,
                IsLocked: _lockedVaults.Contains(vaultId),
                HasPinConfigured: hasPin,
                FailedAttempts: tracker?.FailedAttempts ?? 0,
                LockedOutUntilUtc: remaining > 0 ? until : null,
                RemainingLockoutSeconds: remaining);
        }
    }

    private void NotifyStateChanged(string vaultId, bool hasPin) =>
        LockStateChanged?.Invoke(this, BuildState(vaultId, hasPin));

    private async Task TryAuditAsync(string vaultId, string eventCode, CancellationToken ct)
    {
        if (!File.Exists(appPaths.GetVaultDatabasePath(vaultId)))
        {
            return;
        }

        _ = await auditLogService.AppendAsync(vaultId, eventCode, "vault", vaultId, null, ct).ConfigureAwait(false);
    }

    private static string BuildScope(string vaultId) => $"applock::{vaultId}";

    private sealed record PinRecord(int Iterations, string SaltBase64, string HashBase64, LockoutTracker? Lockout = null);

    private sealed class LockoutTracker
    {
        public int FailedAttempts { get; set; }
        public int LockoutCount { get; set; }
        public DateTimeOffset? LockedOutUntilUtc { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public long? LockedOutUntilMonotonicMs { get; set; }
    }
}
