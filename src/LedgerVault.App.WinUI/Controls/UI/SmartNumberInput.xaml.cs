using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.UI;

/// <summary>
/// Pure decimal-backed numeric input replacing raw WinUI NumberBox (double).
/// Never produces NaN or OverflowException when cleared; accepts both ',' and '.' decimal separators.
/// Includes −/+ stepper buttons, optional suffix badge, and quick preset chips.
/// </summary>
public sealed partial class SmartNumberInput : UserControl
{
    private bool _isUpdating;
    private decimal _value;

    public decimal Minimum { get; set; }
    public decimal Maximum { get; set; } = 1_000_000m;
    public decimal Step { get; set; } = 1m;
    public decimal DefaultValue { get; set; }
    public bool IsInteger { get; set; }

    public event EventHandler<decimal>? ValueChanged;

    public SmartNumberInput()
    {
        InitializeComponent();
        UpdateDisplay();
    }

    public string Header
    {
        get => HeaderBlock.Text;
        set
        {
            HeaderBlock.Text = value ?? string.Empty;
            HeaderBlock.Visibility = string.IsNullOrEmpty(HeaderBlock.Text) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public string Suffix
    {
        get => SuffixText.Text;
        set
        {
            SuffixText.Text = value ?? string.Empty;
            SuffixBadge.Visibility = string.IsNullOrEmpty(SuffixText.Text) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public decimal Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, Minimum, Maximum);
            if (IsInteger)
            {
                clamped = decimal.Round(clamped, 0, MidpointRounding.AwayFromZero);
            }

            _value = clamped;
            UpdateDisplay();
        }
    }

    public int IntValue => (int)Math.Clamp(decimal.Round(_value, 0, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);

    public void SetPresets(params decimal[] presets)
    {
        PresetsPanel.Children.Clear();
        if (presets is null || presets.Length == 0)
        {
            PresetsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var btnStyle = Microsoft.UI.Xaml.Application.Current.Resources["LedgerButtonStyle"] as Style;
        foreach (var preset in presets)
        {
            var btn = new Button
            {
                Content = FormatDecimal(preset),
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
            var captured = preset;
            btn.Click += (_, _) =>
            {
                Value = captured;
                ValueChanged?.Invoke(this, _value);
            };
            PresetsPanel.Children.Add(btn);
        }

        PresetsPanel.Visibility = Visibility.Visible;
    }

    private string FormatDecimal(decimal val) =>
        IsInteger
            ? val.ToString("0", CultureInfo.InvariantCulture)
            : val.ToString("0.####", CultureInfo.InvariantCulture);

    private void UpdateDisplay()
    {
        _isUpdating = true;
        try
        {
            NumberBoxInput.Text = FormatDecimal(_value);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    private void OnDecrementClick(object sender, RoutedEventArgs e)
    {
        Value = _value - Step;
        ValueChanged?.Invoke(this, _value);
    }

    private void OnIncrementClick(object sender, RoutedEventArgs e)
    {
        Value = _value + Step;
        ValueChanged?.Invoke(this, _value);
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdating)
        {
            return;
        }

        var raw = NormalizeNumericText(NumberBoxInput.Text, IsInteger);
        if (string.IsNullOrEmpty(raw))
        {
            _value = Math.Clamp(DefaultValue, Minimum, Maximum);
            ValueChanged?.Invoke(this, _value);
            return;
        }

        if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            _value = Math.Clamp(IsInteger ? decimal.Round(parsed, 0, MidpointRounding.AwayFromZero) : parsed, Minimum, Maximum);
            ValueChanged?.Invoke(this, _value);
        }
    }

    private static string NormalizeNumericText(string? input, bool isInteger)
    {
        var raw = (input ?? string.Empty).Trim().Replace(" ", string.Empty);
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var lastComma = raw.LastIndexOf(',');
        var lastDot = raw.LastIndexOf('.');
        if (lastComma >= 0 && lastDot >= 0)
        {
            // Both separators present: the rightmost one is the decimal separator, the other is thousands.
            return lastDot > lastComma
                ? raw.Replace(",", string.Empty)
                : raw.Replace(".", string.Empty).Replace(',', '.');
        }

        if (lastComma >= 0)
        {
            var commaCount = raw.Count(c => c == ',');
            if (isInteger || commaCount > 1)
            {
                return raw.Replace(",", string.Empty);
            }

            return raw.Replace(',', '.');
        }

        return raw;
    }

    private void OnLostFocus(object sender, RoutedEventArgs e)
    {
        UpdateDisplay();
    }
}
