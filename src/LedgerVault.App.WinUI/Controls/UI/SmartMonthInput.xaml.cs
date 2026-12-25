using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.UI;

/// <summary>
/// Smart yyyy-MM month picker with ‹/› steppers and quick offset chips (0T, +1T, +3T).
/// </summary>
public sealed partial class SmartMonthInput : UserControl
{
    private DateOnly _currentMonth = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);

    public event EventHandler<string>? MonthChanged;

    public SmartMonthInput()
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

    public string MonthKey
    {
        get => _currentMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        set
        {
            if (DateOnly.TryParseExact((value ?? string.Empty).Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                _currentMonth = parsed;
                UpdateDisplay();
            }
        }
    }

    private void UpdateDisplay()
    {
        MonthTextBox.Text = MonthKey;
    }

    private void SetOffsetFromToday(int monthsOffset)
    {
        var now = DateTime.UtcNow;
        _currentMonth = new DateOnly(now.Year, now.Month, 1).AddMonths(monthsOffset);
        UpdateDisplay();
        MonthChanged?.Invoke(this, MonthKey);
    }

    private void OnPrevMonthClick(object sender, RoutedEventArgs e)
    {
        _currentMonth = _currentMonth.AddMonths(-1);
        UpdateDisplay();
        MonthChanged?.Invoke(this, MonthKey);
    }

    private void OnNextMonthClick(object sender, RoutedEventArgs e)
    {
        _currentMonth = _currentMonth.AddMonths(1);
        UpdateDisplay();
        MonthChanged?.Invoke(this, MonthKey);
    }

    private void OnThisMonthClick(object sender, RoutedEventArgs e) => SetOffsetFromToday(0);
    private void OnPlusOneMonthClick(object sender, RoutedEventArgs e) => SetOffsetFromToday(1);
    private void OnPlusThreeMonthsClick(object sender, RoutedEventArgs e) => SetOffsetFromToday(3);

    private void OnMonthLostFocus(object sender, RoutedEventArgs e)
    {
        MonthKey = MonthTextBox.Text;
        UpdateDisplay();
        MonthChanged?.Invoke(this, MonthKey);
    }
}
