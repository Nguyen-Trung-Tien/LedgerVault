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
    DateTimeOffset CheckedAtUtc);

public interface IAppUpdateService
{
    Task<Result<UpdateCheckResult>> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken ct = default);

    Task<Result<string>> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default);

    Task<Result<Unit>> PrepareAndLaunchSilentInstallerAsync(
        string verifiedInstallerPath,
        string activeVaultId,
        Action releaseSingleInstanceMutex,
        CancellationToken ct = default);

    bool VerifySha256(string filePath, string expectedHexSha256);
}
