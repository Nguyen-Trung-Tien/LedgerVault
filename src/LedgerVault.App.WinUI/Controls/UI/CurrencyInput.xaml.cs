using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.UI;

/// <summary>
/// Currency input with live thousand-separator formatting for both VND (1.000.000) and USD/EUR (1,250.50),
/// caret position preservation, strict character filtering, clear currency symbol+code badge,
/// and human-readable magnitude hint (e.g. "1,5 triệu ₫"). Uses long/decimal — zero float/double.
/// </summary>
public sealed partial class CurrencyInput : UserControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(CurrencyInput), new PropertyMetadata(string.Empty, OnHeaderChanged));

    public static readonly DependencyProperty CurrencyCodeProperty = DependencyProperty.Register(
        nameof(CurrencyCode), typeof(string), typeof(CurrencyInput), new PropertyMetadata("VND", OnCurrencyChanged));

    public static readonly DependencyProperty ErrorTextProperty = DependencyProperty.Register(
        nameof(ErrorText), typeof(string), typeof(CurrencyInput), new PropertyMetadata(string.Empty, OnErrorChanged));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(CurrencyInput), new PropertyMetadata(string.Empty, OnTextPropChanged));

    public event EventHandler<long?>? AmountMinorChanged;

    private bool _isFormatting;

    public CurrencyInput()
    {
        InitializeComponent();
        UpdateCurrencyBadge(CurrencyCode);
    }

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string CurrencyCode
    {
        get => (string)GetValue(CurrencyCodeProperty);
        set => SetValue(CurrencyCodeProperty, value);
    }

    public string ErrorText
    {
        get => (string)GetValue(ErrorTextProperty);
        set => SetValue(ErrorTextProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool TryParseMinor(out long amountMinor)
    {
        amountMinor = 0;
        var raw = (AmountBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        if (IsZeroDecimalCurrency(CurrencyCode))
        {
            var digits = new string(raw.Where(char.IsDigit).ToArray());
            return !string.IsNullOrEmpty(digits) && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out amountMinor);
        }

        var normalized = raw.Replace(" ", string.Empty, StringComparison.Ordinal)
                            .Replace(",", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var dec))
        {
            return false;
        }

        amountMinor = (long)decimal.Round(dec * 100m, 0, MidpointRounding.AwayFromZero);
        return true;
    }

    public void SetMinorValue(long amountMinor)
    {
        _isFormatting = true;
        try
        {
            if (IsZeroDecimalCurrency(CurrencyCode))
            {
                AmountBox.Text = amountMinor.ToString("#,##0", CultureInfo.GetCultureInfo("vi-VN"));
            }
            else
            {
                var dec = amountMinor / 100m;
                AmountBox.Text = dec.ToString("#,##0.##", CultureInfo.InvariantCulture);
            }

            Text = AmountBox.Text ?? string.Empty;
            UpdateReadableHint(amountMinor);
        }
        finally
        {
            _isFormatting = false;
        }
    }

    public static void FormatLiveInput(
        string raw,
        string currencyCode,
        int caretIndex,
        out string formatted,
        out int newCaretIndex)
    {
        raw ??= string.Empty;
        caretIndex = Math.Clamp(caretIndex, 0, raw.Length);

        var isZeroDecimal = IsZeroDecimalCurrency(currencyCode);
        var significantBeforeCaret = CountSignificantChars(raw.AsSpan(0, caretIndex), isZeroDecimal);

        if (isZeroDecimal)
        {
            var digits = new string(raw.Where(char.IsDigit).ToArray());
            if (digits.Length == 0)
            {
                formatted = string.Empty;
                newCaretIndex = 0;
                return;
            }

            digits = TrimLeadingZeros(digits);
            formatted = long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
                ? minor.ToString("#,##0", CultureInfo.GetCultureInfo("vi-VN"))
                : digits;
        }
        else
        {
            // Keep digits and at most one decimal dot (max 2 fraction digits)
            var dotSeen = false;
            var intPart = new System.Text.StringBuilder();
            var fracPart = new System.Text.StringBuilder();

            foreach (var ch in raw)
            {
                if (char.IsDigit(ch))
                {
                    if (!dotSeen) intPart.Append(ch);
                    else if (fracPart.Length < 2) fracPart.Append(ch);
                }
                else if (ch == '.' && !dotSeen)
                {
                    dotSeen = true;
                }
            }

            var intStr = intPart.Length == 0 ? (dotSeen ? "0" : string.Empty) : TrimLeadingZeros(intPart.ToString());
            if (intStr.Length == 0 && !dotSeen)
            {
                formatted = string.Empty;
                newCaretIndex = 0;
                return;
            }

            var formattedInt = long.TryParse(intStr, NumberStyles.None, CultureInfo.InvariantCulture, out var whole)
                ? whole.ToString("#,##0", CultureInfo.InvariantCulture)
                : intStr;

            formatted = dotSeen ? $"{formattedInt}.{fracPart}" : formattedInt;
        }

        // Restore caret based on significant character count to the left.
        if (significantBeforeCaret == 0)
        {
            newCaretIndex = 0;
            return;
        }

        var seen = 0;
        newCaretIndex = formatted.Length;
        for (var i = 0; i < formatted.Length; i++)
        {
            var ch = formatted[i];
            if (char.IsDigit(ch) || (!isZeroDecimal && ch == '.'))
            {
                seen++;
                if (seen >= significantBeforeCaret)
                {
                    newCaretIndex = i + 1;
                    break;
                }
            }
        }
    }

    public static string BuildReadableHint(long amountMinor, string currencyCode)
    {
        if (amountMinor <= 0)
        {
            return string.Empty;
        }

        var code = (currencyCode ?? "VND").ToUpperInvariant();
        if (code == "VND")
        {
            if (amountMinor >= 1_000_000_000L)
            {
                return $"≈ {(amountMinor / 1_000_000_000m).ToString("0.##", CultureInfo.GetCultureInfo("vi-VN"))} tỷ ₫";
            }
            if (amountMinor >= 1_000_000L)
            {
                return $"≈ {(amountMinor / 1_000_000m).ToString("0.##", CultureInfo.GetCultureInfo("vi-VN"))} triệu ₫";
            }
            if (amountMinor >= 1_000L)
            {
                return $"≈ {(amountMinor / 1_000m).ToString("0.##", CultureInfo.GetCultureInfo("vi-VN"))} nghìn ₫";
            }
            return $"{amountMinor} ₫";
        }

        var dec = amountMinor / 100m;
        var symbol = GetCurrencySymbol(code);
        return $"{symbol}{dec.ToString("#,##0.00", CultureInfo.InvariantCulture)} {code}";
    }

    private static string GetCurrencySymbol(string code) => code.ToUpperInvariant() switch
    {
        "USD" => "$",
        "EUR" => "€",
        "JPY" => "¥",
        _ => "₫"
    };

    private static bool IsZeroDecimalCurrency(string? code) =>
        string.Equals(code, "VND", StringComparison.OrdinalIgnoreCase)
        || string.Equals(code, "JPY", StringComparison.OrdinalIgnoreCase);

    private static int CountSignificantChars(ReadOnlySpan<char> slice, bool isZeroDecimal)
    {
        var count = 0;
        var dotSeen = false;
        foreach (var ch in slice)
        {
            if (char.IsDigit(ch))
            {
                count++;
            }
            else if (!isZeroDecimal && ch == '.' && !dotSeen)
            {
                dotSeen = true;
                count++;
            }
        }
        return count;
    }

    private static string TrimLeadingZeros(string digits)
    {
        var trimmed = digits.TrimStart('0');
        return trimmed.Length == 0 ? "0" : trimmed;
    }

    private void UpdateCurrencyBadge(string? currencyCode)
    {
        var code = string.IsNullOrWhiteSpace(currencyCode) ? "VND" : currencyCode.Trim().ToUpperInvariant();
        var symbol = GetCurrencySymbol(code);
        CurrencyLabel.Text = $"{symbol} · {code}";
    }

    private void UpdateReadableHint(long? amountMinor)
    {
        var hint = amountMinor is > 0 ? BuildReadableHint(amountMinor.Value, CurrencyCode) : string.Empty;
        ReadableHintBlock.Text = hint;
        ReadableHintBlock.Visibility = string.IsNullOrEmpty(hint) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CurrencyInput input)
        {
            var header = e.NewValue as string ?? string.Empty;
            input.HeaderBlock.Text = header;
            input.HeaderBlock.Visibility = string.IsNullOrEmpty(header) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private static void OnCurrencyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CurrencyInput input)
        {
            input.UpdateCurrencyBadge(e.NewValue as string);
            input.UpdateReadableHint(input.TryParseMinor(out var minor) ? minor : null);
        }
    }

    private static void OnErrorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CurrencyInput input)
        {
            var msg = e.NewValue as string ?? string.Empty;
            input.ErrorBlock.Text = msg;
            input.ErrorBlock.Visibility = string.IsNullOrEmpty(msg) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private static void OnTextPropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CurrencyInput input)
        {
            var val = e.NewValue as string ?? string.Empty;
            if (!string.Equals(input.AmountBox.Text, val, StringComparison.Ordinal))
            {
                input.AmountBox.Text = val;
            }
        }
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isFormatting)
        {
            return;
        }

        var raw = AmountBox.Text ?? string.Empty;
        var caret = AmountBox.SelectionStart;

        FormatLiveInput(raw, CurrencyCode, caret, out var formatted, out var newCaret);
        if (!string.Equals(raw, formatted, StringComparison.Ordinal))
        {
            _isFormatting = true;
            try
            {
                AmountBox.Text = formatted;
                AmountBox.SelectionStart = Math.Clamp(newCaret, 0, formatted.Length);
            }
            finally
            {
                _isFormatting = false;
            }
        }

        Text = AmountBox.Text ?? string.Empty;
        long? parsed = TryParseMinor(out var parsedMinor) ? parsedMinor : null;
        UpdateReadableHint(parsed);
        AmountMinorChanged?.Invoke(this, parsed);
    }
}
