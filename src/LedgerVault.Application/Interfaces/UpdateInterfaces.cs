using LedgerVault.Application.Common;

namespace LedgerVault.Application.Interfaces;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string? InstallerDownloadUrl,
    string? Sha256ChecksumUrl,
    string? ReleaseNotesUrl,
    string? AssetFileName,
    DateTimeOffset CheckedAtUtc,
    string? ExpectedSha256 = null)
{
    public bool HasChecksum =>
        !string.IsNullOrWhiteSpace(Sha256ChecksumUrl) ||
        !string.IsNullOrWhiteSpace(ExpectedSha256);
}

public interface IAppUpdateService
{
    Task<Result<UpdateCheckResult>> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken ct = default);

    Task<Result<string>> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default);

    Task<Result<string>> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        bool allowUnverified,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default) => DownloadAndVerifyInstallerAsync(update, progress, ct);

    Task<Result<Unit>> PrepareAndLaunchSilentInstallerAsync(
        string verifiedInstallerPath,
        string activeVaultId,
        Action releaseSingleInstanceMutex,
        CancellationToken ct = default);

    Task<int> CleanupDownloadedInstallersAsync(CancellationToken ct = default);

    bool VerifySha256(string filePath, string expectedHexSha256);
}
