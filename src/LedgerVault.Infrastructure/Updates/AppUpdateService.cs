using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Infrastructure.Database;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Updates;

/// <summary>
/// Checks GitHub Releases for newer LedgerVault builds (with fallback from /releases/latest to /releases),
/// downloads the Inno Setup installer, verifies SHA-256 via SHA256SUMS.txt or GitHub asset digest
/// (with explicit opt-in fallback when a manual release lacks checksum metadata),
/// safely checkpoints SQLite WAL, clears connection pools, releases the Single-Instance Mutex,
/// and launches /VERYSILENT.
/// </summary>
public sealed class AppUpdateService(
    IAppPaths appPaths,
    ISqliteConnectionFactory connectionFactory,
    ILogger<AppUpdateService> logger,
    string latestReleaseApiUrl = AppUpdateService.DefaultReleaseApiUrl,
    HttpClient? httpClient = null,
    ISafePathValidator? pathValidator = null) : IAppUpdateService, IDisposable
{
    public const string DefaultRepositoryUrl = "https://github.com/Nguyen-Trung-Tien/LedgerVault";
    public const string DefaultReleasesPageUrl = DefaultRepositoryUrl + "/releases";
    public const string DefaultReleaseApiUrl = "https://api.github.com/repos/Nguyen-Trung-Tien/LedgerVault/releases/latest";
    public const string DefaultReleasesListApiUrl = "https://api.github.com/repos/Nguyen-Trung-Tien/LedgerVault/releases?per_page=10";

    private readonly bool _ownsHttpClient = httpClient is null;
    private readonly HttpClient _httpClient = httpClient ?? CreateHttpClient();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _verifiedHashes = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsAllowedUpdateHost(Uri uri)
    {
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var host = uri.Host;
        return string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "api.github.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var version = typeof(AppUpdateService).Assembly.GetName().Version?.ToString(3) ?? "1.2.0";
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LedgerVault", version));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    public async Task<Result<UpdateCheckResult>> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken ct = default)
    {
        try
        {
            var currentNormalized = NormalizeVersion(currentVersion);
            using var doc = await FetchBestReleaseDocumentAsync(ct).ConfigureAwait(false);
            if (doc is null)
            {
                return ErrorCatalog.Fail<UpdateCheckResult>(ErrorCodes.InternalUnexpected);
            }

            var root = doc.RootElement;
            var releaseElement = SelectReleaseElement(root);
            if (releaseElement is null)
            {
                return Result<UpdateCheckResult>.Ok(new UpdateCheckResult(
                    IsUpdateAvailable: false,
                    CurrentVersion: currentNormalized,
                    LatestVersion: currentNormalized,
                    InstallerDownloadUrl: null,
                    Sha256ChecksumUrl: null,
                    ReleaseNotesUrl: DefaultReleasesPageUrl,
                    AssetFileName: null,
                    CheckedAtUtc: DateTimeOffset.UtcNow,
                    ExpectedSha256: null));
            }

            var release = releaseElement.Value;
            var tagName = release.TryGetProperty("tag_name", out var tagEl)
                ? tagEl.GetString() ?? currentVersion
                : currentVersion;
            var latestNormalized = NormalizeVersion(tagName);
            var htmlUrl = release.TryGetProperty("html_url", out var htmlEl)
                ? htmlEl.GetString()
                : DefaultReleasesPageUrl;

            var (installerUrl, assetFileName, expectedSha256, checksumUrl) = ExtractReleaseAssets(release);

            var isNewer = CompareVersions(latestNormalized, currentNormalized) > 0;
            var isAvailable = isNewer && !string.IsNullOrWhiteSpace(installerUrl);

            return Result<UpdateCheckResult>.Ok(new UpdateCheckResult(
                IsUpdateAvailable: isAvailable,
                CurrentVersion: currentNormalized,
                LatestVersion: latestNormalized,
                InstallerDownloadUrl: installerUrl,
                Sha256ChecksumUrl: checksumUrl,
                ReleaseNotesUrl: htmlUrl ?? DefaultReleasesPageUrl,
                AssetFileName: assetFileName,
                CheckedAtUtc: DateTimeOffset.UtcNow,
                ExpectedSha256: expectedSha256));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to check for updates.");
            return ErrorCatalog.Fail<UpdateCheckResult>(ErrorCodes.InternalUnexpected);
        }
    }

    private async Task<JsonDocument?> FetchBestReleaseDocumentAsync(CancellationToken ct)
    {
        using (var response = await _httpClient.GetAsync(latestReleaseApiUrl, ct).ConfigureAwait(false))
        {
            if (response.IsSuccessStatusCode)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            }

            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                logger.LogWarning("Update check returned HTTP {StatusCode} from {Url}.", (int)response.StatusCode, latestReleaseApiUrl);
                return null;
            }

            logger.LogInformation("No release returned by /releases/latest (404); falling back to releases list.");
        }

        // Fallback to releases list endpoint (handles prereleases or releases without the 'latest' flag).
        var fallbackUrl = DeriveReleasesListUrl(latestReleaseApiUrl);
        using var fallbackResponse = await _httpClient.GetAsync(fallbackUrl, ct).ConfigureAwait(false);
        if (!fallbackResponse.IsSuccessStatusCode)
        {
            logger.LogWarning("Fallback update check returned HTTP {StatusCode} from {Url}.", (int)fallbackResponse.StatusCode, fallbackUrl);
            return null;
        }

        await using var fallbackStream = await fallbackResponse.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(fallbackStream, cancellationToken: ct).ConfigureAwait(false);
    }

    private static string DeriveReleasesListUrl(string apiUrl)
    {
        const string latestSuffix = "/releases/latest";
        if (apiUrl.EndsWith(latestSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return apiUrl[..^latestSuffix.Length] + "/releases?per_page=10";
        }

        return DefaultReleasesListApiUrl;
    }

    private static JsonElement? SelectReleaseElement(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            return root;
        }

        if (root.ValueKind == JsonValueKind.Array)
        {
            JsonElement? bestStable = null;
            JsonElement? bestAny = null;

            foreach (var item in root.EnumerateArray())
            {
                var isDraft = item.TryGetProperty("draft", out var dEl) && dEl.ValueKind == JsonValueKind.True;
                if (isDraft)
                {
                    continue;
                }

                var isPre = item.TryGetProperty("prerelease", out var pEl) && pEl.ValueKind == JsonValueKind.True;
                bestAny ??= item;
                if (!isPre)
                {
                    bestStable ??= item;
                }
            }

            return bestStable ?? bestAny;
        }

        return null;
    }

    private static (string? InstallerUrl, string? AssetFileName, string? ExpectedSha256, string? ChecksumUrl) ExtractReleaseAssets(JsonElement release)
    {
        string? preferredInstallerUrl = null;
        string? preferredAssetName = null;
        string? preferredDigest = null;

        string? fallbackInstallerUrl = null;
        string? fallbackAssetName = null;
        string? fallbackDigest = null;

        string? checksumUrl = null;

        if (!release.TryGetProperty("assets", out var assetsEl) || assetsEl.ValueKind != JsonValueKind.Array)
        {
            return (null, null, null, null);
        }

        foreach (var asset in assetsEl.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            var digest = asset.TryGetProperty("digest", out var digEl)
                ? ParseGitHubAssetDigest(digEl.GetString())
                : null;

            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                if (name.Contains("LedgerVault-Setup", StringComparison.OrdinalIgnoreCase))
                {
                    preferredInstallerUrl = url;
                    preferredAssetName = name;
                    preferredDigest = digest;
                }
                else if (name.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("installer", StringComparison.OrdinalIgnoreCase))
                {
                    fallbackInstallerUrl ??= url;
                    fallbackAssetName ??= name;
                    fallbackDigest ??= digest;
                }
            }
            else if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                checksumUrl = url;
            }
        }

        return preferredInstallerUrl is not null
            ? (preferredInstallerUrl, preferredAssetName, preferredDigest, checksumUrl)
            : (fallbackInstallerUrl, fallbackAssetName, fallbackDigest, checksumUrl);
    }

    public Task<Result<string>> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default) =>
        DownloadAndVerifyInstallerAsync(update, allowUnverified: false, progress, ct);

    public async Task<Result<string>> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        bool allowUnverified,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(update.InstallerDownloadUrl) ||
            string.IsNullOrWhiteSpace(update.AssetFileName))
        {
            return ErrorCatalog.Fail<string>(ErrorCodes.ValidationRequired);
        }

        if (!update.HasChecksum && !allowUnverified)
        {
            return ErrorCatalog.Fail<string>(ErrorCodes.ValidationRequired);
        }

        // Enforce HTTPS + GitHub host allowlist for update payloads.
        if (!Uri.TryCreate(update.InstallerDownloadUrl, UriKind.Absolute, out var installerUri) ||
            !IsAllowedUpdateHost(installerUri))
        {
            return ErrorCatalog.Fail<string>(ErrorCodes.IoPathTraversal);
        }

        Uri? checksumUri = null;
        if (!string.IsNullOrWhiteSpace(update.Sha256ChecksumUrl))
        {
            if (!Uri.TryCreate(update.Sha256ChecksumUrl, UriKind.Absolute, out checksumUri) ||
                !IsAllowedUpdateHost(checksumUri))
            {
                return ErrorCatalog.Fail<string>(ErrorCodes.IoPathTraversal);
            }
        }

        var safeFileName = Path.GetFileName(update.AssetFileName);
        if (string.IsNullOrWhiteSpace(safeFileName) || !safeFileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return ErrorCatalog.Fail<string>(ErrorCodes.IoPathTraversal);
        }

        var updatesDir = Path.Combine(appPaths.TempDirectory, "updates");
        Directory.CreateDirectory(updatesDir);
        var destinationPath = Path.Combine(updatesDir, safeFileName);
        var tempPath = destinationPath + ".download";

        try
        {
            // 1. Resolve expected SHA-256: prefer SHA256SUMS.txt, fallback to GitHub asset digest.
            string? expectedHash = null;
            if (checksumUri is not null)
            {
                try
                {
                    var sumsText = await _httpClient.GetStringAsync(checksumUri, ct).ConfigureAwait(false);
                    expectedHash = ParseExpectedSha256(sumsText, safeFileName);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Could not fetch SHA256SUMS.txt; falling back to asset digest if available.");
                }
            }

            expectedHash ??= update.ExpectedSha256;

            if (string.IsNullOrWhiteSpace(expectedHash) && !allowUnverified)
            {
                logger.LogError("No SHA-256 checksum available for {FileName}.", safeFileName);
                return ErrorCatalog.Fail<string>(ErrorCodes.CryptoDecryptFailed);
            }

            // 2. Stream installer download with progress reporting.
            using var response = await _httpClient.GetAsync(installerUri, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? 0;
            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var target = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long received = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    received += read;
                    if (totalBytes > 0)
                    {
                        var percent = (int)Math.Clamp((received * 100L) / totalBytes, 0, 100);
                        progress?.Report(new TaskProgress("update-download", "update.downloading", (int)(received / 1024), (int)(totalBytes / 1024), percent));
                    }
                }
            }

            // 3. Strictly verify SHA-256 whenever a checksum is available.
            if (!string.IsNullOrWhiteSpace(expectedHash))
            {
                if (!VerifySha256(tempPath, expectedHash))
                {
                    TryDelete(tempPath);
                    logger.LogError("SHA-256 mismatch for downloaded installer {FileName}. File deleted.", safeFileName);
                    return ErrorCatalog.Fail<string>(ErrorCodes.CryptoDecryptFailed);
                }
            }
            else
            {
                logger.LogWarning("Installer {FileName} downloaded with explicit user opt-in without published SHA-256 checksum.", safeFileName);
            }

            File.Move(tempPath, destinationPath, overwrite: true);
            if (!string.IsNullOrWhiteSpace(expectedHash))
            {
                _verifiedHashes[Path.GetFullPath(destinationPath)] = expectedHash;
            }
            logger.LogInformation("Downloaded update installer ready: {FileName}.", safeFileName);
            return Result<string>.Ok(destinationPath);
        }
        catch (OperationCanceledException)
        {
            TryDelete(tempPath);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(tempPath);
            logger.LogError(ex, "Failed to download or verify installer update.");
            return ErrorCatalog.Fail<string>(ErrorCodes.InternalUnexpected);
        }
    }

    public async Task<Result<Unit>> PrepareAndLaunchSilentInstallerAsync(
        string verifiedInstallerPath,
        string activeVaultId,
        Action releaseSingleInstanceMutex,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(verifiedInstallerPath))
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileNotFound);
        }

        var updatesDir = Path.Combine(appPaths.TempDirectory, "updates");
        var validator = pathValidator ?? new Security.SafePathValidator();
        var pathCheck = validator.ValidateUnderRoot(verifiedInstallerPath, updatesDir, [".exe"]);
        if (!pathCheck.IsSuccess || pathCheck.Value is null)
        {
            return Result<Unit>.Fail(pathCheck.Error ?? ErrorCatalog.Create(ErrorCodes.IoPathTraversal));
        }

        verifiedInstallerPath = pathCheck.Value;
        if (!File.Exists(verifiedInstallerPath))
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileNotFound);
        }

        // Anti-TOCTOU: re-verify SHA-256 immediately before launching installer if hash was recorded
        if (_verifiedHashes.TryGetValue(Path.GetFullPath(verifiedInstallerPath), out var expectedSha)
            && !VerifySha256(verifiedInstallerPath, expectedSha))
        {
            TryDelete(verifiedInstallerPath);
            logger.LogError("Installer SHA-256 re-verification failed immediately before launch.");
            return ErrorCatalog.Fail<Unit>(ErrorCodes.CryptoDecryptFailed);
        }

        // 1. Safely flush SQLite WAL and clear all connection pools.
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(appPaths.GetVaultDatabasePath(activeVaultId)))
            {
                var connRes = await connectionFactory.OpenVaultConnectionAsync(activeVaultId, ct).ConfigureAwait(false);
                if (connRes.IsSuccess && connRes.Value is not null)
                {
                    await using var conn = connRes.Value;
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                    await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            SqliteConnection.ClearAllPools();
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }

        // 2. Release single-instance Mutex before spawning the silent installer.
        releaseSingleInstanceMutex();

        // 3. Launch Inno Setup silent update.
        var psi = new ProcessStartInfo
        {
            FileName = Path.GetFullPath(verifiedInstallerPath),
            Arguments = "/VERYSILENT /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
            UseShellExecute = true
        };

        var started = Process.Start(psi);
        if (started is null)
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.InternalUnexpected);
        }

        logger.LogInformation("Launched silent installer update {Installer}.", Path.GetFileName(verifiedInstallerPath));
        return Result<Unit>.Ok(Unit.Value);
    }

    public async Task<int> CleanupDownloadedInstallersAsync(CancellationToken ct = default)
    {
        var updatesDir = Path.Combine(appPaths.TempDirectory, "updates");
        if (!Directory.Exists(updatesDir))
        {
            return 0;
        }

        var validator = pathValidator ?? new Security.SafePathValidator();
        var deletedCount = 0;
        int[] retryDelaysMs = [0, 500, 1500, 3000];

        string[] candidates;
        try
        {
            candidates = Directory.GetFiles(updatesDir, "*.exe", SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetFiles(updatesDir, "*.download", SearchOption.TopDirectoryOnly))
                .ToArray();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to enumerate downloaded update installers for cleanup.");
            return 0;
        }

        foreach (var file in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var check = validator.ValidateUnderRoot(file, updatesDir);
            if (!check.IsSuccess || check.Value is null)
            {
                continue;
            }

            foreach (var delayMs in retryDelaysMs)
            {
                if (delayMs > 0)
                {
                    await Task.Delay(delayMs, ct).ConfigureAwait(false);
                }

                try
                {
                    if (!File.Exists(check.Value))
                    {
                        break;
                    }

                    File.Delete(check.Value);
                    deletedCount++;
                    logger.LogInformation("Cleaned up downloaded update installer: {FileName}.", Path.GetFileName(check.Value));
                    break;
                }
                catch (IOException)
                {
                    // Installer process may still be releasing its executable lock right after relaunch; retry.
                }
                catch (UnauthorizedAccessException)
                {
                    // Retry briefly if AV scanner or installer teardown briefly holds handle.
                }
            }
        }

        return deletedCount;
    }

    public bool VerifySha256(string filePath, string expectedHexSha256)
    {
        if (!File.Exists(filePath) || string.IsNullOrWhiteSpace(expectedHexSha256))
        {
            return false;
        }

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var actualHash = Convert.ToHexString(SHA256.HashData(stream));
        return CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(actualHash),
            TryConvertHex(expectedHexSha256.Trim()));
    }

    public static string? ParseExpectedSha256(string sha256SumsContent, string assetFileName)
    {
        if (string.IsNullOrWhiteSpace(sha256SumsContent) || string.IsNullOrWhiteSpace(assetFileName))
        {
            return null;
        }

        foreach (var rawLine in sha256SumsContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = rawLine.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 &&
                string.Equals(Path.GetFileName(parts[^1].TrimStart('*')), assetFileName, StringComparison.OrdinalIgnoreCase))
            {
                return parts[0];
            }
        }

        return null;
    }

    public static string? ParseGitHubAssetDigest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return null;
        }

        var trimmed = digest.Trim();
        const string prefix = "sha256:";
        if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var hex = trimmed[prefix.Length..].Trim();
            return hex.Length == 64 && TryConvertHex(hex).Length == 32 ? hex : null;
        }

        return trimmed.Length == 64 && TryConvertHex(trimmed).Length == 32 ? trimmed : null;
    }

    private static string NormalizeVersion(string version)
    {
        var trimmed = version.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        var dashIndex = trimmed.IndexOf('-');
        if (dashIndex > 0)
        {
            trimmed = trimmed[..dashIndex];
        }

        return trimmed;
    }

    private static int CompareVersions(string left, string right)
    {
        if (Version.TryParse(left, out var lv) && Version.TryParse(right, out var rv))
        {
            return lv.CompareTo(rv);
        }

        return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] TryConvertHex(string hex)
    {
        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return [];
        }
    }

    private static void TryDelete(string path)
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

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
