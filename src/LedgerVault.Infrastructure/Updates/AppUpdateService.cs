using System.Diagnostics;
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
/// Checks GitHub Releases for newer LedgerVault builds, downloads the Inno Setup installer,
/// verifies its SHA-256 checksum, safely checkpoints SQLite WAL, clears connection pools,
/// releases the Single-Instance Mutex, and launches /VERYSILENT.
/// </summary>
public sealed class AppUpdateService(
    IAppPaths appPaths,
    ISqliteConnectionFactory connectionFactory,
    ILogger<AppUpdateService> logger,
    string latestReleaseApiUrl = AppUpdateService.DefaultReleaseApiUrl) : IAppUpdateService, IDisposable
{
    public const string DefaultReleaseApiUrl = "https://api.github.com/repos/ledgervault/ledgervault/releases/latest";

    private readonly HttpClient _httpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LedgerVault", "0.1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public async Task<Result<UpdateCheckResult>> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken ct = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync(latestReleaseApiUrl, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Update check returned HTTP {StatusCode}.", (int)response.StatusCode);
                return ErrorCatalog.Fail<UpdateCheckResult>(ErrorCodes.InternalUnexpected);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? currentVersion : currentVersion;
            var latestNormalized = NormalizeVersion(tagName);
            var currentNormalized = NormalizeVersion(currentVersion);
            var htmlUrl = root.TryGetProperty("html_url", out var htmlEl) ? htmlEl.GetString() : null;

            string? installerUrl = null;
            string? assetFileName = null;
            string? checksumUrl = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                    var url = asset.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(url))
                    {
                        continue;
                    }

                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                        name.Contains("LedgerVault-Setup", StringComparison.OrdinalIgnoreCase))
                    {
                        installerUrl = url;
                        assetFileName = name;
                    }
                    else if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumUrl = url;
                    }
                }
            }

            var isAvailable = CompareVersions(latestNormalized, currentNormalized) > 0 &&
                              !string.IsNullOrWhiteSpace(installerUrl) &&
                              !string.IsNullOrWhiteSpace(checksumUrl);

            return Result<UpdateCheckResult>.Ok(new UpdateCheckResult(
                IsUpdateAvailable: isAvailable,
                CurrentVersion: currentNormalized,
                LatestVersion: latestNormalized,
                InstallerDownloadUrl: installerUrl,
                Sha256ChecksumUrl: checksumUrl,
                ReleaseNotesUrl: htmlUrl,
                AssetFileName: assetFileName,
                CheckedAtUtc: DateTimeOffset.UtcNow));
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

    public async Task<Result<string>> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(update.InstallerDownloadUrl) ||
            string.IsNullOrWhiteSpace(update.Sha256ChecksumUrl) ||
            string.IsNullOrWhiteSpace(update.AssetFileName))
        {
            return ErrorCatalog.Fail<string>(ErrorCodes.ValidationRequired);
        }

        // Enforce HTTPS only for update payloads.
        if (!Uri.TryCreate(update.InstallerDownloadUrl, UriKind.Absolute, out var installerUri) ||
            !string.Equals(installerUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !Uri.TryCreate(update.Sha256ChecksumUrl, UriKind.Absolute, out var checksumUri) ||
            !string.Equals(checksumUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return ErrorCatalog.Fail<string>(ErrorCodes.IoPathTraversal);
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
            // 1. Download SHA256SUMS.txt and extract expected digest for the installer asset.
            var sumsText = await _httpClient.GetStringAsync(checksumUri, ct).ConfigureAwait(false);
            var expectedHash = ParseExpectedSha256(sumsText, safeFileName);
            if (string.IsNullOrWhiteSpace(expectedHash))
            {
                logger.LogError("SHA256SUMS.txt did not contain an entry for {FileName}.", safeFileName);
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

            // 3. Strictly verify SHA-256 before moving to executable path.
            if (!VerifySha256(tempPath, expectedHash))
            {
                TryDelete(tempPath);
                logger.LogError("SHA-256 mismatch for downloaded installer {FileName}. File deleted.", safeFileName);
                return ErrorCatalog.Fail<string>(ErrorCodes.CryptoDecryptFailed);
            }

            File.Move(tempPath, destinationPath, overwrite: true);
            logger.LogInformation("Downloaded and SHA-256 verified update installer: {FileName}.", safeFileName);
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
        if (string.IsNullOrWhiteSpace(verifiedInstallerPath) || !File.Exists(verifiedInstallerPath))
        {
            return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileNotFound);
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

    private static string NormalizeVersion(string version)
    {
        var trimmed = version.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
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

    public void Dispose() => _httpClient.Dispose();
}
