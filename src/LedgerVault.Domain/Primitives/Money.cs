using System.Globalization;

namespace LedgerVault.Domain.Primitives;

public readonly record struct Money(long AmountMinor, Currency Currency)
{
    public static Money Zero(Currency currency) => new(0L, currency);

    public static Money FromMajor(decimal majorAmount, Currency currency)
    {
        var scale = Pow10(currency.Exponent);
        var scaled = decimal.Round(majorAmount * scale, 0, MidpointRounding.AwayFromZero);
        return new Money(checked((long)scaled), currency);
    }

    public decimal ToMajor()
    {
        var scale = Pow10(Currency.Exponent);
        return AmountMinor / (decimal)scale;
    }

    public Money Add(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(checked(AmountMinor + other.AmountMinor), Currency);
    }

    public Money Subtract(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(checked(AmountMinor - other.AmountMinor), Currency);
    }

    public Money Negate() => new(checked(-AmountMinor), Currency);

    public Money ConvertTo(Currency targetCurrency, decimal exchangeRate)
    {
        if (exchangeRate <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(exchangeRate), "Exchange rate must be positive.");
        }

        if (Currency == targetCurrency)
        {
            return this;
        }

        var sourceMajor = ToMajor();
        var targetMajor = sourceMajor * exchangeRate;
        return FromMajor(targetMajor, targetCurrency);
    }

    public string Format(CultureInfo? culture = null)
    {
        var effectiveCulture = culture ?? CultureInfo.InvariantCulture;
        var major = ToMajor();
        return Currency.Exponent == 0
            ? string.Format(effectiveCulture, "{0:N0} {1}", major, Currency.Code)
            : string.Format(effectiveCulture, "{0:N2} {1}", major, Currency.Code);
    }

    private void EnsureSameCurrency(Money other)
    {
        if (Currency != other.Currency)
        {
            throw new InvalidOperationException(
                $"Cannot operate on different currencies: {Currency.Code} vs {other.Currency.Code}.");
        }
    }

    private static long Pow10(int exponent) => exponent switch
    {
        0 => 1L,
        1 => 10L,
        2 => 100L,
        3 => 1_000L,
        4 => 10_000L,
        _ => throw new ArgumentOutOfRangeException(nameof(exponent), "Unsupported currency exponent.")
    };
}
