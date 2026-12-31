using LedgerVault.Application.Common;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Entities;

namespace LedgerVault.Application.Interfaces;

/// <summary>
/// OS-backed secret storage port (Windows DPAPI / Credential Manager).
/// Never persists plaintext secrets to disk.
/// </summary>
public interface ISecretStorePort
{
    Task<Result<Unit>> StoreSecretAsync(
        string scope,
        string secretName,
        ReadOnlyMemory<byte> secretBytes,
        CancellationToken ct = default);

    Task<Result<byte[]>> RetrieveSecretAsync(
        string scope,
        string secretName,
        CancellationToken ct = default);

    Task<bool> ExistsAsync(string scope, string secretName, CancellationToken ct = default);

    Task<Result<Unit>> DeleteSecretAsync(string scope, string secretName, CancellationToken ct = default);
}

/// <summary>
/// Result of generating or rotating a Vault Recovery Key envelope.
/// </summary>
public sealed record RecoveryKeyEnvelopeInfo(
    string RecoveryKeyFormatted,
    string EnvelopePath,
    string CreatedAtUtc);

/// <summary>
/// Cryptographic service for Recovery Key wrapping/unwrapping and DPAPI-independent Backup encryption.
/// </summary>
public interface IVaultCryptoService
{
    string GenerateRecoveryKey();
    bool ValidateRecoveryKeyFormat(string recoveryKey);

    Task<Result<RecoveryKeyEnvelopeInfo>> CreateRecoveryEnvelopeAsync(
        string vaultId,
        ReadOnlyMemory<byte> masterKey,
        CancellationToken ct = default);

    Task<Result<byte[]>> UnwrapMasterKeyWithRecoveryKeyAsync(
        string vaultId,
        string recoveryKey,
        CancellationToken ct = default);

    Task<Result<RecoveryKeyEnvelopeInfo>> RotateRecoveryKeyAsync(
        string vaultId,
        ReadOnlyMemory<byte> masterKey,
        CancellationToken ct = default);

    Task<Result<byte[]>> EncryptBackupPayloadAsync(
        ReadOnlyMemory<byte> plaintextPayload,
        string backupPassword,
        CancellationToken ct = default);

    Task<Result<byte[]>> DecryptBackupPayloadAsync(
        ReadOnlyMemory<byte> encryptedPackage,
        string backupPassword,
        CancellationToken ct = default);

    Task<Result<Unit>> EncryptBackupFileAsync(
        string sourceFilePath,
        string destinationBackupPath,
        string backupPassword,
        CancellationToken ct = default);

    Task<Result<Unit>> DecryptBackupFileAsync(
        string sourceBackupPath,
        string destinationFilePath,
        string backupPassword,
        CancellationToken ct = default);
}

public sealed record FileAccessOptions(
    IReadOnlyCollection<string>? AllowedExtensions = null,
    long MaxSizeBytes = 15L * 1024L * 1024L,
    bool RequireExists = false,
    bool CheckWritePermission = false,
    bool CheckMagicBytes = false,
    long RequiredFreeBytes = 0);

/// <summary>
/// Hardened file guard wrapping Path.GetFullPath(), root containment, size, permissions, and magic bytes.
/// </summary>
public interface IFileSystemGuard
{
    Task<Result<string>> ValidateFileAsync(
        string candidatePath,
        string allowedRoot,
        FileAccessOptions? options = null,
        CancellationToken ct = default);

    Task<Result<string>> ValidateExternalFileAsync(
        string candidatePath,
        FileAccessOptions? options = null,
        CancellationToken ct = default);

    Result<Unit> EnsureDirectoryWritable(string directoryPath, long requiredFreeBytes = 0);
}

/// <summary>
/// Progress snapshot emitted by IBackgroundTaskRunner.
/// </summary>
public sealed record TaskProgress(
    string TaskId,
    string StageKey,
    int Completed,
    int Total,
    int Percent);

/// <summary>
/// Bounded-concurrency background worker supporting progress reporting, mid-flight cancellation,
/// and deterministic resource cleanup.
/// </summary>
public interface IBackgroundTaskRunner
{
    int ActiveTaskCount { get; }

    Task<Result<T>> RunAsync<T>(
        string taskId,
        Func<IProgress<TaskProgress>, CancellationToken, Task<Result<T>>> work,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default);

    bool Cancel(string taskId);
    void CancelAll();
}

/// <summary>
/// Read model for journal entry listings in the Transactions ledger view.
/// </summary>
public sealed record JournalEntrySummary(
    JournalEntry Entry,
    long TotalDebitMinor,
    string Currency,
    int LineCount,
    string AccountsSummary);

/// <summary>
/// Server-side (SQL) paged result envelope for large ledgers.
/// </summary>
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize);

/// <summary>
/// Core transactional double-entry ledger write/query contract with Optimistic Locking.
/// </summary>
public interface ILedgerService
{
    Task<Result<IReadOnlyList<JournalEntrySummary>>> ListJournalEntriesAsync(
        string vaultId,
        string? searchQuery = null,
        int limit = 200,
        CancellationToken ct = default,
        int offset = 0);

    Task<Result<PagedResult<JournalEntrySummary>>> ListJournalEntriesPagedAsync(
        string vaultId,
        string? searchQuery = null,
        string? statusFilter = null,
        string? entryTypeFilter = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default,
        string? entryDateFilter = null,
        string? accountNameFilter = null);

    Task<Result<JournalEntry>> PostJournalEntryAsync(
        PostJournalEntryRequest request,
        CancellationToken ct = default);

    Task<Result<JournalEntry>> UpdateJournalEntryAsync(
        UpdateJournalEntryRequest request,
        CancellationToken ct = default);

    Task<Result<JournalEntry>> ReconcileEntryAsync(
        string vaultId,
        string entryId,
        int expectedVersion,
        CancellationToken ct = default);

    Task<Result<JournalEntry>> UnreconcileEntryAsync(
        string vaultId,
        string entryId,
        int expectedVersion,
        CancellationToken ct = default);

    Task<Result<JournalEntry>> ReverseEntryAsync(
        string vaultId,
        string entryId,
        string reversalDate,
        int expectedVersion,
        CancellationToken ct = default);

    Task<Result<JournalEntry>> VoidEntryAsync(
        string vaultId,
        string entryId,
        int expectedVersion,
        CancellationToken ct = default);

    Task<Result<JournalEntry?>> GetEntryByIdAsync(
        string vaultId,
        string entryId,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<JournalLine>>> GetEntryLinesAsync(
        string vaultId,
        string entryId,
        CancellationToken ct = default);
}
