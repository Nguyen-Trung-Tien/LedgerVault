using LedgerVault.Domain.Primitives;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class CurrencyConverterTests
{
    [Fact]
    public void ConvertMinor_UsdToVnd_UsesCanonicalMajorPerMajorRate()
    {
        // $1,000.00 (100,000 cents) at 25,500 VND/USD = 25,500,000 VND
        var vnd = CurrencyConverter.ConvertMinor(100_000, "USD", "VND", 25_500m);
        Assert.Equal(25_500_000L, vnd);
    }

    [Fact]
    public void ConvertMinor_VndToUsd_UsesCanonicalMajorPerMajorRate()
    {
        // 25,000,000 VND at 0.00004 USD/VND = $1,000.00 (100,000 cents)
        var usdCents = CurrencyConverter.ConvertMinor(25_000_000, "VND", "USD", 0.00004m);
        Assert.Equal(100_000L, usdCents);
    }

    [Fact]
    public void ComputeMajorRate_FxTransfer_ReturnsCanonicalMajorRateNotMinorRatio()
    {
        // $1,000.00 (100,000 cents) -> 25,000,000 VND => major rate = 25,000 (NOT 250!)
        var rate = CurrencyConverter.ComputeMajorRate(100_000, "USD", 25_000_000, "VND");
        Assert.Equal(25_000m, rate);
        Assert.True(CurrencyConverter.IsBaseAmountConsistent(100_000, "USD", 25_000_000, "VND", rate));
    }

    [Fact]
    public void ConvertMinor_SameCurrency_ReturnsIdenticalAmount()
    {
        Assert.Equal(500_000L, CurrencyConverter.ConvertMinor(500_000, "VND", "VND", 1m));
        Assert.Equal(12_345L, CurrencyConverter.ConvertMinor(12_345, "USD", "USD", 1m));
    }
}
