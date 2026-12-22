using System.Globalization;

namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Pure locale-aware currency and date formatter using integer minor units (zero float/double).
/// </summary>
public static class LocaleFormatter
{
    public static string FormatMoney(long amountMinor, string currencyCode, string language = "vi", bool masked = false)
    {
        if (masked)
        {
            return "••••••";
        }

        var culture = GetCulture(language);
        var normalized = string.IsNullOrWhiteSpace(currencyCode) ? "VND" : currencyCode.Trim().ToUpperInvariant();

        return normalized switch
        {
            "USD" => (amountMinor / 100m).ToString("#,##0.00", culture) + " USD",
            _ => amountMinor.ToString("#,##0", culture) + " ₫"
        };
    }

    public static string FormatDate(DateOnly date, string language = "vi")
    {
        var culture = GetCulture(language);
        return language == "vi"
            ? date.ToString("dd/MM/yyyy", culture)
            : date.ToString("yyyy-MM-dd", culture);
    }

    public static string FormatDateTime(DateTimeOffset dateTime, string language = "vi")
    {
        var culture = GetCulture(language);
        return language == "vi"
            ? dateTime.ToLocalTime().ToString("dd/MM/yyyy HH:mm", culture)
            : dateTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm", culture);
    }

    private static CultureInfo GetCulture(string language) =>
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("en-US")
            : CultureInfo.GetCultureInfo("vi-VN");
}
