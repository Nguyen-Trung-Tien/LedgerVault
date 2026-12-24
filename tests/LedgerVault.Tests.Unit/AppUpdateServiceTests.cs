using System.Net;
using System.Security.Cryptography;
using System.Text;
using LedgerVault.Infrastructure.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class AppUpdateServiceTests
{
    [Fact]
    public void DefaultReleaseApiUrl_PointsToOfficialRepository()
    {
        Assert.Equal(
            "https://api.github.com/repos/Nguyen-Trung-Tien/LedgerVault/releases/latest",
            AppUpdateService.DefaultReleaseApiUrl);
        Assert.Equal(
            "https://github.com/Nguyen-Trung-Tien/LedgerVault/releases",
            AppUpdateService.DefaultReleasesPageUrl);
    }

    [Fact]
    public void ParseGitHubAssetDigest_ExtractsValidSha256()
    {
        var validHex = "deadbeef11111111222222223333333344444444555555556666666677777777";
        Assert.Equal(validHex, AppUpdateService.ParseGitHubAssetDigest($"sha256:{validHex}"));
        Assert.Equal(validHex, AppUpdateService.ParseGitHubAssetDigest(validHex));
        Assert.Null(AppUpdateService.ParseGitHubAssetDigest("sha256:invalid"));
        Assert.Null(AppUpdateService.ParseGitHubAssetDigest(null));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_FallsBackToReleasesListOn404AndDetectsAssetWithoutSumsFile()
    {
        var digestHex = "aaaaaaaaaaaaaaaa111111112222222233333333444444445555555566666666";
        var listJson = $$"""
            [
              {
                "tag_name": "v1.1.0",
                "draft": false,
                "prerelease": false,
                "html_url": "https://github.com/Nguyen-Trung-Tien/LedgerVault/releases/tag/v1.1.0",
                "assets": [
                  {
                    "name": "LedgerVault-Setup-1.1.0-x64.exe",
                    "browser_download_url": "https://github.com/Nguyen-Trung-Tien/LedgerVault/releases/download/v1.1.0/LedgerVault-Setup-1.1.0-x64.exe",
                    "digest": "sha256:{{digestHex}}"
                  }
                ]
              }
            ]
            """;

        using var httpClient = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri?.AbsolutePath.EndsWith("/releases/latest", StringComparison.OrdinalIgnoreCase) == true)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(listJson, Encoding.UTF8, "application/json")
            };
        }));

        using var service = new AppUpdateService(
            new DummyAppPaths(),
            null!,
            NullLogger<AppUpdateService>.Instance,
            AppUpdateService.DefaultReleaseApiUrl,
            httpClient);

        var res = await service.CheckForUpdatesAsync("1.0.0");

        Assert.True(res.IsSuccess);
        Assert.NotNull(res.Value);
        Assert.True(res.Value.IsUpdateAvailable);
        Assert.Equal("1.1.0", res.Value.LatestVersion);
        Assert.Equal("LedgerVault-Setup-1.1.0-x64.exe", res.Value.AssetFileName);
        Assert.Equal(digestHex, res.Value.ExpectedSha256);
        Assert.True(res.Value.HasChecksum);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ReportsAvailableEvenWhenNoChecksumPublished()
    {
        const string releaseJson = """
            {
              "tag_name": "v1.2.0",
              "html_url": "https://github.com/Nguyen-Trung-Tien/LedgerVault/releases/tag/v1.2.0",
              "assets": [
                {
                  "name": "LedgerVault-Setup-1.2.0-x64.exe",
                  "browser_download_url": "https://github.com/Nguyen-Trung-Tien/LedgerVault/releases/download/v1.2.0/LedgerVault-Setup-1.2.0-x64.exe"
                }
              ]
            }
            """;

        using var httpClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
        }));

        using var service = new AppUpdateService(
            new DummyAppPaths(),
            null!,
            NullLogger<AppUpdateService>.Instance,
            AppUpdateService.DefaultReleaseApiUrl,
            httpClient);

        var res = await service.CheckForUpdatesAsync("1.0.0");

        Assert.True(res.IsSuccess);
        Assert.NotNull(res.Value);
        Assert.True(res.Value.IsUpdateAvailable);
        Assert.False(res.Value.HasChecksum);
    }

    [Fact]
    public void ParseExpectedSha256_FindsMatchingAssetDigest()
    {
        const string sums = """
            aaaaaaaa11111111222222223333333344444444555555556666666677777777  LedgerVault-v0.2.0-win-x64.zip
            deadbeef11111111222222223333333344444444555555556666666677777777 *LedgerVault-Setup-0.2.0-x64.exe
            """;

        var parsed = AppUpdateService.ParseExpectedSha256(sums, "LedgerVault-Setup-0.2.0-x64.exe");

        Assert.Equal("deadbeef11111111222222223333333344444444555555556666666677777777", parsed);
    }

    [Fact]
    public void ParseExpectedSha256_ReturnsNullWhenAssetMissing()
    {
        const string sums = "aaaaaaaa11111111222222223333333344444444555555556666666677777777  other.zip";

        var parsed = AppUpdateService.ParseExpectedSha256(sums, "LedgerVault-Setup-0.2.0-x64.exe");

        Assert.Null(parsed);
    }

    [Fact]
    public void VerifySha256_AcceptsValidHashAndRejectsTamperedHash()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"lv-sha-test-{Guid.NewGuid():N}.bin");
        try
        {
            var payload = Encoding.UTF8.GetBytes("LedgerVault installer payload verification test");
            File.WriteAllBytes(tempFile, payload);
            var validHash = Convert.ToHexString(SHA256.HashData(payload));

            using var service = new AppUpdateService(
                new DummyAppPaths(),
                null!,
                NullLogger<AppUpdateService>.Instance);

            Assert.True(service.VerifySha256(tempFile, validHash));
            Assert.True(service.VerifySha256(tempFile, validHash.ToLowerInvariant()));
            Assert.False(service.VerifySha256(tempFile, new string('0', 64)));
            Assert.False(service.VerifySha256(tempFile, "not-valid-hex"));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task CleanupDownloadedInstallersAsync_DeletesExeAndDownloadFilesInTempUpdatesOnly()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"lv_upd_cleanup_{Guid.NewGuid():N}");
        var updatesDir = Path.Combine(tempRoot, "temp", "updates");
        Directory.CreateDirectory(updatesDir);
        var setupExe = Path.Combine(updatesDir, "LedgerVault-Setup-1.2.0-x64.exe");
        var partialDownload = Path.Combine(updatesDir, "LedgerVault-Setup-1.2.0-x64.exe.download");
        var unrelatedOutside = Path.Combine(tempRoot, "keep-me.exe");

        try
        {
            await File.WriteAllTextAsync(setupExe, "fake-exe");
            await File.WriteAllTextAsync(partialDownload, "fake-partial");
            await File.WriteAllTextAsync(unrelatedOutside, "must-remain");

            var paths = new LedgerVault.Infrastructure.Paths.AppPaths(tempRoot);
            using var service = new AppUpdateService(paths, null!, NullLogger<AppUpdateService>.Instance);

            var removed = await service.CleanupDownloadedInstallersAsync();
            Assert.Equal(2, removed);
            Assert.False(File.Exists(setupExe));
            Assert.False(File.Exists(partialDownload));
            Assert.True(File.Exists(unrelatedOutside));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class DummyAppPaths : LedgerVault.Application.Interfaces.IAppPaths
    {
        public string BaseDirectory => Path.GetTempPath();
        public string VaultsDirectory => Path.GetTempPath();
        public string ConfigDirectory => Path.GetTempPath();
        public string LogsDirectory => Path.GetTempPath();
        public string TempDirectory => Path.GetTempPath();
        public string SettingsFilePath => Path.Combine(Path.GetTempPath(), "settings.json");
        public string GetVaultDirectory(string vaultId) => Path.GetTempPath();
        public string GetVaultDatabasePath(string vaultId) => Path.Combine(Path.GetTempPath(), "ledger.db");
        public string GetVaultKeyPath(string vaultId) => Path.Combine(Path.GetTempPath(), "vault.key.dpapi");
        public string GetVaultBackupsDirectory(string vaultId) => Path.GetTempPath();
    }
}
