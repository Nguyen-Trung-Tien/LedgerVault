using LedgerVault.Application.Common;
using LedgerVault.Application.Config;
using LedgerVault.Application.Models;
using LedgerVault.Domain.Entities;

namespace LedgerVault.Application.Interfaces;

public interface IAppPaths
{
    string BaseDirectory { get; }
    string VaultsDirectory { get; }
    string ConfigDirectory { get; }
    string LogsDirectory { get; }
    string TempDirectory { get; }
    string SettingsFilePath { get; }
    string GetVaultDirectory(string vaultId);
    string GetVaultDatabasePath(string vaultId);
    string GetVaultKeyPath(string vaultId);
    string GetVaultBackupsDirectory(string vaultId);
}

public interface ICorrelationContext
{
    string CorrelationId { get; }
    IDisposable BeginScope(string correlationId);
}

public interface ISafePathValidator
{
    Result<string> ValidateUnderRoot(string candidatePath, string allowedRoot, IReadOnlyCollection<string>? allowedExtensions = null);
    Result<string> ValidateExternalPath(string candidatePath, IReadOnlyCollection<string>? allowedExtensions = null);
    bool HasValidMagicBytes(ReadOnlySpan<byte> headerBytes, string extension);
}

public interface IKeyStore
{
    Task<Result<byte[]>> GetOrCreateVaultKeyAsync(string vaultId, CancellationToken ct = default);
    Task<Result<Unit>> SaveVaultKeyAsync(string vaultId, ReadOnlyMemory<byte> keyBytes, CancellationToken ct = default);
}

public interface ISettingsService
{
    AppSettings Current { get; }
    bool WasRecoveredFromCorruption { get; }
    Task<Result<AppSettings>> LoadAsync(CancellationToken ct = default);
    Task<Result<Unit>> SaveAsync(AppSettings settings, CancellationToken ct = default);
}

public interface IMigrationRunner
{
    Task<Result<MigrationResult>> RunPendingMigrationsAsync(string vaultId, CancellationToken ct = default);
}

public interface ISeedRunner
{
    Task<Result<SeedResult>> RunSeedAsync(string vaultId, CancellationToken ct = default);
}

public interface IDatabaseBootstrapper
{
    Task<Result<StartupDiagnostics>> BootstrapAsync(string vaultId, CancellationToken ct = default);
    Task<Result<string>> RunIntegrityCheckAsync(string vaultId, CancellationToken ct = default);
    void InvalidateCache(string vaultId);
}

public interface IAuditLogService
{
    Task<Result<Unit>> AppendAsync(
        string vaultId,
        string eventCode,
        string entityType,
        string? entityId = null,
        string? metadataJson = null,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<AuditLog>>> GetRecentAsync(
        string vaultId,
        int limit = 100,
        CancellationToken ct = default);
}
