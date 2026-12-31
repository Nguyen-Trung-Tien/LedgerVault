using System.Globalization;
using LedgerVault.Application.Validation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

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

    public static readonly DependencyProperty ShowQuickChipsProperty = DependencyProperty.Register(
        nameof(ShowQuickChips), typeof(bool), typeof(CurrencyInput), new PropertyMetadata(false, OnShowQuickChipsChanged));

    public event EventHandler<long?>? AmountMinorChanged;

    private bool _isFormatting;

    public CurrencyInput()
    {
        InitializeComponent();
        UpdateCurrencyBadge(CurrencyCode);
    }

    public bool ShowQuickChips
    {
        get => (bool)GetValue(ShowQuickChipsProperty);
        set => SetValue(ShowQuickChipsProperty, value);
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
        var raw = (AmountBox.Text ?? string.Empty).Trim();
        return SmartAmountParser.TryEvaluateMinor(raw, CurrencyCode, out amountMinor, out _);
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

    private void UpdateReadableHint(long? amountMinor, bool isExpression = false)
    {
        if (amountMinor is not > 0)
        {
            ReadableHintBlock.Text = string.Empty;
            ReadableHintBlock.Visibility = Visibility.Collapsed;
            return;
        }

        var baseHint = BuildReadableHint(amountMinor.Value, CurrencyCode);
        if (isExpression)
        {
            var exact = IsZeroDecimalCurrency(CurrencyCode)
                ? $"{amountMinor.Value.ToString("#,##0", CultureInfo.GetCultureInfo("vi-VN"))} {GetCurrencySymbol(CurrencyCode)}"
                : $"{GetCurrencySymbol(CurrencyCode)}{(amountMinor.Value / 100m).ToString("#,##0.00", CultureInfo.InvariantCulture)}";
            ReadableHintBlock.Text = $"= {exact}  ({baseHint})";
        }
        else
        {
            ReadableHintBlock.Text = baseHint;
        }

        ReadableHintBlock.Visibility = Visibility.Visible;
    }

    private void ResolveExpressionIfNeeded()
    {
        var raw = AmountBox.Text ?? string.Empty;
        if (!SmartAmountParser.IsExpressionOrShorthand(raw))
        {
            return;
        }

        if (SmartAmountParser.TryEvaluateMinor(raw, CurrencyCode, out var minor, out _) && minor >= 0)
        {
            SetMinorValue(minor);
            AmountMinorChanged?.Invoke(this, minor);
        }
    }

    private void RebuildQuickChips()
    {
        QuickChipsPanel.Children.Clear();
        if (!ShowQuickChips)
        {
            QuickChipsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var isZeroDec = IsZeroDecimalCurrency(CurrencyCode);
        (string Label, long DeltaMinor, bool IsMultiply, bool IsClear)[] chips = isZeroDec
            ? [("+50k", 50_000L, false, false), ("+100k", 100_000L, false, false), ("+500k", 500_000L, false, false), ("×1k", 1_000L, true, false), ("C", 0L, false, true)]
            : [("+$10", 1_000L, false, false), ("+$50", 5_000L, false, false), ("+$100", 10_000L, false, false), ("C", 0L, false, true)];

        var btnStyle = Microsoft.UI.Xaml.Application.Current.Resources["LedgerButtonStyle"] as Style;
        foreach (var chip in chips)
        {
            var btn = new Button
            {
                Content = chip.Label,
                MinHeight = 22,
                Height = 22,
                MinWidth = 0,
                Padding = new Thickness(7, 0, 7, 0),
                FontSize = 11,
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1)
            };
            if (btnStyle is not null)
            {
                btn.Style = btnStyle;
            }
            var captured = chip;
            btn.Click += (_, _) =>
            {
                if (captured.IsClear)
                {
                    _isFormatting = true;
                    try
                    {
                        AmountBox.Text = string.Empty;
                        Text = string.Empty;
                        UpdateReadableHint(null);
                    }
                    finally
                    {
                        _isFormatting = false;
                    }
                    AmountMinorChanged?.Invoke(this, null);
                    return;
                }

                TryParseMinor(out var cur);
                const long maxSafeMinor = 999_999_999_999_999L;
                long next;
                try
                {
                    next = captured.IsMultiply
                        ? (cur > 0 ? checked(cur * captured.DeltaMinor) : captured.DeltaMinor)
                        : checked(Math.Max(0L, cur) + captured.DeltaMinor);
                    if (next > maxSafeMinor)
                    {
                        next = maxSafeMinor;
                    }
                }
                catch (OverflowException)
                {
                    next = maxSafeMinor;
                }
                SetMinorValue(next);
                AmountMinorChanged?.Invoke(this, next);
            };
            QuickChipsPanel.Children.Add(btn);
        }

        QuickChipsPanel.Visibility = Visibility.Visible;
    }

    private static void OnShowQuickChipsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CurrencyInput input)
        {
            input.RebuildQuickChips();
        }
    }

    private static void OnCurrencyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CurrencyInput input)
        {
            input.UpdateCurrencyBadge(e.NewValue as string);
            input.RebuildQuickChips();
            var raw = input.AmountBox.Text ?? string.Empty;
            var isExpr = SmartAmountParser.IsExpressionOrShorthand(raw);
            input.UpdateReadableHint(input.TryParseMinor(out var minor) ? minor : null, isExpr);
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

    private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CurrencyInput input)
        {
            var header = e.NewValue as string ?? string.Empty;
            input.HeaderBlock.Text = header;
            input.HeaderBlock.Visibility = string.IsNullOrEmpty(header) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void OnAmountBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            ResolveExpressionIfNeeded();
        }
    }

    private void OnAmountBoxLostFocus(object sender, RoutedEventArgs e)
    {
        ResolveExpressionIfNeeded();
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isFormatting)
        {
            return;
        }

        var raw = AmountBox.Text ?? string.Empty;
        var isExpr = SmartAmountParser.IsExpressionOrShorthand(raw);

        if (!isExpr)
        {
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
        }

        Text = AmountBox.Text ?? string.Empty;
        long? parsed = TryParseMinor(out var parsedMinor) ? parsedMinor : null;
        UpdateReadableHint(parsed, isExpr);
        AmountMinorChanged?.Invoke(this, parsed);
    }
}
