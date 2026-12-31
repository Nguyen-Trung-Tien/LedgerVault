using System.Globalization;
using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace LedgerVault.App.WinUI.Controls.UI;

/// <summary>
/// Smart yyyy-MM month picker with ‹/› steppers and quick offset chips (0T/+1T/+3T or 0M/+1M/+3M).
/// </summary>
public sealed partial class SmartMonthInput : UserControl
{
    private readonly LocalizationService? _loc;
    private DateOnly _currentMonth = new(DateTime.Now.Year, DateTime.Now.Month, 1);

    public event EventHandler<string>? MonthChanged;

    public SmartMonthInput()
    {
        InitializeComponent();
        _loc = App.Services.GetService<LocalizationService>();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ApplyChipLabels();
        UpdateDisplay();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loc is not null)
        {
            _loc.LanguageChanged -= OnLanguageChanged;
            _loc.LanguageChanged += OnLanguageChanged;
        }
        ApplyChipLabels();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_loc is not null)
        {
            _loc.LanguageChanged -= OnLanguageChanged;
        }
    }

    private void OnLanguageChanged(object? sender, string lang) =>
        UiThread.Run(ApplyChipLabels);

    private void ApplyChipLabels()
    {
        var isEn = string.Equals(_loc?.CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);
        ThisMonthBtn.Content = isEn ? "0M" : "0T";
        NextMonthBtn.Content = isEn ? "+1M" : "+1T";
        PlusThreeBtn.Content = isEn ? "+3M" : "+3T";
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
        var now = DateTime.Now;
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

    private void OnMonthKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            CommitTypedMonth();
        }
    }

    private void OnMonthLostFocus(object sender, RoutedEventArgs e)
    {
        CommitTypedMonth();
    }

    private void CommitTypedMonth()
    {
        var prev = _currentMonth;
        MonthKey = MonthTextBox.Text;
        UpdateDisplay();
        if (_currentMonth != prev)
        {
            MonthChanged?.Invoke(this, MonthKey);
        }
    }
}
