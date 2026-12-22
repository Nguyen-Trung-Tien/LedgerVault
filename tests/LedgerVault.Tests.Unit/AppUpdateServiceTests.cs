using System.Security.Cryptography;
using System.Text;
using LedgerVault.Infrastructure.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class AppUpdateServiceTests
{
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
