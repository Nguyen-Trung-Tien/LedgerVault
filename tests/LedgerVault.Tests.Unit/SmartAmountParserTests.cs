using LedgerVault.Application.Validation;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class SmartAmountParserTests
{
    [Theory]
    [InlineData("50k", "VND", 50_000L)]
    [InlineData("50K", "VND", 50_000L)]
    [InlineData("1.5tr", "VND", 1_500_000L)]
    [InlineData("1,5tr", "VND", 1_500_000L)]
    [InlineData("2ty", "VND", 2_000_000_000L)]
    [InlineData("1.2tỷ", "VND", 1_200_000_000L)]
    [InlineData("3m", "VND", 3_000_000L)]
    [InlineData("150k+30k", "VND", 180_000L)]
    [InlineData("2tr/4", "VND", 500_000L)]
    [InlineData("(100k+50k)*2", "VND", 300_000L)]
    [InlineData("100*1000", "VND", 100_000L)]
    [InlineData("1.500.000", "VND", 1_500_000L)]
    [InlineData("12.5", "USD", 1_250L)]
    [InlineData("10+2.5", "USD", 1_250L)]
    [InlineData("1,250.50", "USD", 125_050L)]
    public void TryEvaluateMinor_ParsesShorthandsAndExpressions(string input, string currency, long expected)
    {
        var ok = SmartAmountParser.TryEvaluateMinor(input, currency, out var actual, out _);
        Assert.True(ok);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("", "VND")]
    [InlineData("   ", "VND")]
    [InlineData("150k+", "VND")]
    [InlineData("100/0", "VND")]
    [InlineData("abc", "VND")]
    [InlineData("10xyz", "VND")]
    public void TryEvaluateMinor_RejectsInvalidExpressions(string input, string currency)
    {
        var ok = SmartAmountParser.TryEvaluateMinor(input, currency, out _, out _);
        Assert.False(ok);
    }
}
