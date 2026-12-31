using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Security;
using LedgerVault.Infrastructure.Updates;
using Serilog.Events;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class SecurityHardeningTests
{
    private readonly SafePathValidator _validator = new();

    [Theory]
    [InlineData(@"\\evil-server\share\bank.csv")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\?\C:\Windows\System32\cmd.exe")]
    [InlineData(@"C:relative.csv")]
    [InlineData(@"C:\Temp\CON.tar.gz")]
    [InlineData(@"C:\Temp\NUL.pdf.txt")]
    [InlineData(@"C:\Temp\file.csv:ads")]
    public void SafePathValidator_BlocksUncDeviceDriveRelativeAndMultiDotReservedNames(string unsafePath)
    {
        var res = _validator.ValidateExternalPath(unsafePath);
        Assert.False(res.IsSuccess);
    }

    [Theory]
    [InlineData("https://github.com/Nguyen-Trung-Tien/LedgerVault/releases/download/v1.3.2/Setup.exe", true)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/setup.exe", true)]
    [InlineData("https://release-assets.githubusercontent.com/setup.exe", true)]
    [InlineData("http://github.com/Nguyen-Trung-Tien/LedgerVault/setup.exe", false)]
    [InlineData("https://evil.com/setup.exe", false)]
    [InlineData("https://github.com.evil.com/setup.exe", false)]
    public void AppUpdateService_EnforcesHttpsGitHubHostAllowlist(string url, bool expectedAllowed)
    {
        var uri = new Uri(url);
        Assert.Equal(expectedAllowed, AppUpdateService.IsAllowedUpdateHost(uri));
    }

    [Fact]
    public void SensitiveDataMasker_MasksNestedStructureValues()
    {
        var nested = new StructureValue(
        [
            new LogEventProperty("vaultId", new ScalarValue("default")),
            new LogEventProperty("pin", new ScalarValue("123456")),
            new LogEventProperty("recoveryKey", new ScalarValue("ABCD-1234"))
        ]);

        var masked = (StructureValue)SensitiveDataMasker.MaskPropertyValue("payload", nested);
        var props = masked.Properties.ToDictionary(p => p.Name, p => ((ScalarValue)p.Value).Value?.ToString());

        Assert.Equal("default", props["vaultId"]);
        Assert.Equal("[REDACTED]", props["pin"]);
        Assert.Equal("[REDACTED]", props["recoveryKey"]);
    }
}
