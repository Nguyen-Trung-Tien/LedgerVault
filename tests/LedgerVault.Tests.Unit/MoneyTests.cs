using LedgerVault.Domain.Primitives;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class MoneyTests
{
    [Fact]
    public void FromMajor_And_ToMajor_PreserveExactPrecision()
    {
        var vnd = Money.FromMajor(1_250_500m, Currency.Vnd);
        Assert.Equal(1_250_500L, vnd.AmountMinor);
        Assert.Equal(1_250_500m, vnd.ToMajor());

        var usd = Money.FromMajor(123.45m, Currency.Usd);
        Assert.Equal(12_345L, usd.AmountMinor);
        Assert.Equal(123.45m, usd.ToMajor());
    }

    [Fact]
    public void Add_SameCurrency_SumsMinorUnits()
    {
        var a = new Money(50_000, Currency.Vnd);
        var b = new Money(25_000, Currency.Vnd);
        Assert.Equal(new Money(75_000, Currency.Vnd), a.Add(b));
    }

    [Fact]
    public void Add_DifferentCurrency_Throws()
    {
        var vnd = new Money(10_000, Currency.Vnd);
        var usd = new Money(100, Currency.Usd);
        Assert.Throws<InvalidOperationException>(() => vnd.Add(usd));
    }

    [Fact]
    public void ConvertTo_UsesDecimalAwayFromZeroRounding()
    {
        var usd = new Money(1_000, Currency.Usd); // 10.00 USD
        var vnd = usd.ConvertTo(Currency.Vnd, 25_450.5m);
        Assert.Equal(254_505L, vnd.AmountMinor);
    }
}
