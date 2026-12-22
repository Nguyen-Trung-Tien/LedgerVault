using LedgerVault.Application.Common;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Security;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class SecurityAndLoggingTests
{
    private readonly SafePathValidator _validator = new();

    [Fact]
    public void SafePathValidator_BlocksTraversalAndReservedNames()
    {
        var root = Path.Combine(Path.GetTempPath(), "lv_safe_root");
        Assert.False(_validator.ValidateUnderRoot(Path.Combine(root, "..", "outside.png"), root).IsSuccess);
        Assert.False(_validator.ValidateUnderRoot(Path.Combine(root, "CON.png"), root).IsSuccess);
        Assert.False(_validator.ValidateUnderRoot(Path.Combine(root, "file.png:ads"), root).IsSuccess);
        Assert.False(_validator.ValidateUnderRoot(Path.Combine(root, "file\0.png"), root).IsSuccess);

        var ok = _validator.ValidateUnderRoot(Path.Combine(root, "receipt.png"), root, [".png", ".jpg"]);
        Assert.True(ok.IsSuccess);
    }

    [Fact]
    public void SafePathValidator_ValidatesMagicBytes()
    {
        Assert.True(_validator.HasValidMagicBytes([0xFF, 0xD8, 0xFF, 0xE0], ".jpg"));
        Assert.True(_validator.HasValidMagicBytes([0x89, 0x50, 0x4E, 0x47], ".png"));
        Assert.True(_validator.HasValidMagicBytes([0x25, 0x50, 0x44, 0x46, 0x2D], ".pdf"));
        Assert.False(_validator.HasValidMagicBytes([0x00, 0x01, 0x02, 0x03], ".png"));
    }

    [Fact]
    public void SensitiveDataMasker_RedactsSecrets()
    {
        Assert.True(SensitiveDataMasker.IsSensitiveKey("password"));
        Assert.True(SensitiveDataMasker.IsSensitiveKey("pin"));
        Assert.True(SensitiveDataMasker.IsSensitiveKey("masterKey"));
        Assert.True(SensitiveDataMasker.IsSensitiveKey("amountMinor"));

        var masked = SensitiveDataMasker.MaskText("opening db key=abcdef123456 pin:123456");
        Assert.DoesNotContain("abcdef123456", masked);
        Assert.DoesNotContain("123456", masked);
        Assert.Contains("[REDACTED]", masked);
    }

    [Fact]
    public void Result_Ok_And_Fail_WorkCorrectly()
    {
        var ok = Result<int>.Ok(42);
        Assert.True(ok.IsSuccess);
        Assert.Equal(42, ok.Value);

        var fail = Result<int>.Fail(ErrorCodes.LedgerUnbalanced, ErrorI18nKeys.LedgerUnbalanced);
        Assert.False(fail.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerUnbalanced, fail.Error?.Code);
    }
}
