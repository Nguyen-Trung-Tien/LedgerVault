using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.UI;

/// <summary>
/// Currency input with tabular-nums right alignment, currency unit badge, and inline validation error.
/// Uses long minor units — zero float/double.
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

    public CurrencyInput()
    {
        InitializeComponent();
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
        var digits = new string((AmountBox.Text ?? string.Empty).Where(char.IsDigit).ToArray());
        return !string.IsNullOrEmpty(digits) && long.TryParse(digits, out amountMinor);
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
            input.CurrencyLabel.Text = (e.NewValue as string ?? "VND").ToUpperInvariant();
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
        Text = AmountBox.Text;
        AmountMinorChanged?.Invoke(this, TryParseMinor(out var minor) ? minor : null);
    }
}
