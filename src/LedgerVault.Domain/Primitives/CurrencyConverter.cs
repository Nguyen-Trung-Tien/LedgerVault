using System.Globalization;

namespace LedgerVault.Domain.Primitives;

/// <summary>
/// Single canonical FX converter using strict major-per-major rate convention:
/// 1 unit of <c>sourceCurrency</c> (major) = <c>majorPerMajorRate</c> units of <c>targetCurrency</c> (major).
/// Example: USD -> VND uses rate 25000 (1 USD = 25,000 VND); VND -> USD uses rate 0.00004 (1 VND = 0.00004 USD).
/// Strictly decimal/long arithmetic — zero binary floating-point.
/// </summary>
public static class CurrencyConverter
{
    public static decimal GetScale(string currencyCode)
    {
        var exp = Currency.TryFromCode(currencyCode, out var cur) ? cur.Exponent : 0;
        decimal scale = 1m;
        for (var i = 0; i < exp; i++)
        {
            scale *= 10m;
        }

        return scale;
    }

    public static decimal GetDefaultMajorRate(string sourceCurrency, string targetCurrency)
    {
        var src = sourceCurrency.Trim().ToUpperInvariant();
        var dst = targetCurrency.Trim().ToUpperInvariant();
        if (string.Equals(src, dst, StringComparison.Ordinal))
        {
            return 1m;
        }

        return (src, dst) switch
        {
            ("USD", "VND") => 25000m,
            ("VND", "USD") => 0.00004m,
            _ => 1m
        };
    }

    public static long ConvertMinor(
        long amountMinor,
        string sourceCurrency,
        string targetCurrency,
        decimal majorPerMajorRate)
    {
        if (string.Equals(sourceCurrency, targetCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return amountMinor;
        }

        if (majorPerMajorRate <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(majorPerMajorRate), "FX rate must be positive.");
        }

        var srcScale = GetScale(sourceCurrency);
        var dstScale = GetScale(targetCurrency);
        var majorSource = amountMinor / srcScale;
        var minorTarget = majorSource * majorPerMajorRate * dstScale;
        return checked((long)Math.Round(minorTarget, 0, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// Computes the canonical major-per-major rate from two minor amounts in different currencies.
    /// Returns: 1 sourceMajor = rate targetMajor.
    /// </summary>
    public static decimal ComputeMajorRate(
        long sourceMinor,
        string sourceCurrency,
        long targetMinor,
        string targetCurrency)
    {
        if (sourceMinor <= 0 || targetMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceMinor), "Amounts must be positive to compute FX rate.");
        }

        if (string.Equals(sourceCurrency, targetCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return 1m;
        }

        var srcMajor = sourceMinor / GetScale(sourceCurrency);
        var dstMajor = targetMinor / GetScale(targetCurrency);
        return dstMajor / srcMajor;
    }

    public static string FormatRate(decimal majorPerMajorRate) =>
        majorPerMajorRate.ToString("0.########", CultureInfo.InvariantCulture);

    public static bool TryParsePositiveRate(string? rateText, out decimal rate)
    {
        if (decimal.TryParse(rateText, NumberStyles.Number, CultureInfo.InvariantCulture, out rate) && rate > 0m)
        {
            return true;
        }

        rate = 0m;
        return false;
    }

    /// <summary>
    /// Validates that <c>baseAmountMinor</c> matches <c>ConvertMinor(amountMinor, currency, baseCurrency, majorRate)</c>
    /// within a +/- 1 minor unit rounding tolerance.
    /// </summary>
    public static bool IsBaseAmountConsistent(
        long amountMinor,
        string currency,
        long baseAmountMinor,
        string baseCurrency,
        decimal majorPerMajorRate,
        long toleranceMinor = 1)
    {
        if (string.Equals(currency, baseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return amountMinor == baseAmountMinor && majorPerMajorRate == 1m;
        }

        if (majorPerMajorRate <= 0m)
        {
            return false;
        }

        var expected = ConvertMinor(amountMinor, currency, baseCurrency, majorPerMajorRate);
        return Math.Abs(expected - baseAmountMinor) <= toleranceMinor;
    }
}
