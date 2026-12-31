using System.Globalization;
using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace LedgerVault.App.WinUI.Controls.UI;

/// <summary>
/// Smart locale-aware date input replacing raw WinUI CalendarDatePicker.
/// Displays dd/MM/yyyy for Vietnamese (vi) and yyyy-MM-dd for English (en),
/// always outputs canonical ISO yyyy-MM-dd via IsoDate, supports shorthand typing
/// (25/12, 25122026, 25/12/2026, 2026-12-25), ‹/› day steppers, popup CalendarView,
/// weekday + relative hint, and quick chips (Today, Yesterday, -7d, Month start).
/// </summary>
public sealed partial class SmartDateInput : UserControl
{
    public static readonly DependencyProperty ShowQuickChipsProperty = DependencyProperty.Register(
        nameof(ShowQuickChips), typeof(bool), typeof(SmartDateInput), new PropertyMetadata(true, OnShowQuickChipsChanged));

    private readonly LocalizationService? _loc;
    private DateOnly _date = DateOnly.FromDateTime(DateTime.Now);
    private bool _suppressCalendarSync;

    public event EventHandler<DateOnly>? DateChanged;

    public SmartDateInput()
    {
        InitializeComponent();
        _loc = App.Services.GetService<LocalizationService>();
        Loaded += (_, _) =>
        {
            if (_loc is not null)
            {
                _loc.LanguageChanged -= OnLanguageChanged;
                _loc.LanguageChanged += OnLanguageChanged;
            }
            ApplyLocalizedChrome();
            UpdateDisplay();
        };
        Unloaded += (_, _) =>
        {
            if (_loc is not null)
            {
                _loc.LanguageChanged -= OnLanguageChanged;
            }
        };
        ApplyLocalizedChrome();
        UpdateDisplay();
    }

    public bool ShowQuickChips
    {
        get => (bool)GetValue(ShowQuickChipsProperty);
        set => SetValue(ShowQuickChipsProperty, value);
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

    public DateOnly Date
    {
        get => _date;
        set
        {
            _date = value;
            UpdateDisplay();
        }
    }

    public string IsoDate
    {
        get => _date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        set
        {
            if (TryParseSmartDate(value, out var parsed))
            {
                _date = parsed;
                UpdateDisplay();
            }
        }
    }

    private bool IsVietnamese =>
        string.Equals(_loc?.CurrentLanguage ?? "vi", "vi", StringComparison.OrdinalIgnoreCase);

    private void OnLanguageChanged(object? sender, string _)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ApplyLocalizedChrome();
            UpdateDisplay();
        });
    }

    private static void OnShowQuickChipsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SmartDateInput input)
        {
            input.QuickChipsPanel.Visibility = e.NewValue is true ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ApplyLocalizedChrome()
    {
        TodayChipBtn.Content = _loc?.GetString("Date.Today", "Hôm nay") ?? "Hôm nay";
        YesterdayChipBtn.Content = _loc?.GetString("Date.Yesterday", "Hôm qua") ?? "Hôm qua";
        LastWeekChipBtn.Content = _loc?.GetString("Date.LastWeek", "-7N") ?? "-7N";
        MonthStartChipBtn.Content = _loc?.GetString("Date.MonthStart", "Đầu tháng") ?? "Đầu tháng";
        DateTextBox.PlaceholderText = IsVietnamese ? "dd/MM/yyyy" : "yyyy-MM-dd";
    }

    private void UpdateDisplay()
    {
        DateTextBox.Text = IsVietnamese
            ? _date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : _date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var culture = CultureInfo.GetCultureInfo(IsVietnamese ? "vi-VN" : "en-US");
        var weekday = _date.ToDateTime(TimeOnly.MinValue).ToString("dddd", culture);
        var today = DateOnly.FromDateTime(DateTime.Now);
        var delta = _date.DayNumber - today.DayNumber;
        var relative = delta switch
        {
            0 => _loc?.GetString("Date.Today", "Hôm nay") ?? "Hôm nay",
            -1 => _loc?.GetString("Date.Yesterday", "Hôm qua") ?? "Hôm qua",
            _ => string.Empty
        };

        WeekdayHintText.Text = string.IsNullOrEmpty(relative) ? weekday : $"{weekday} · {relative}";
    }

    private void SetDateAndNotify(DateOnly next)
    {
        if (_date == next)
        {
            UpdateDisplay();
            return;
        }

        _date = next;
        UpdateDisplay();
        DateChanged?.Invoke(this, _date);
    }

    private void OnPrevDayClick(object sender, RoutedEventArgs e) => SetDateAndNotify(_date.AddDays(-1));
    private void OnNextDayClick(object sender, RoutedEventArgs e) => SetDateAndNotify(_date.AddDays(1));
    private void OnTodayClick(object sender, RoutedEventArgs e) => SetDateAndNotify(DateOnly.FromDateTime(DateTime.Now));
    private void OnYesterdayClick(object sender, RoutedEventArgs e) => SetDateAndNotify(DateOnly.FromDateTime(DateTime.Now).AddDays(-1));
    private void OnLastWeekClick(object sender, RoutedEventArgs e) => SetDateAndNotify(DateOnly.FromDateTime(DateTime.Now).AddDays(-7));
    private void OnMonthStartClick(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        SetDateAndNotify(new DateOnly(now.Year, now.Month, 1));
    }

    private void OnDateLostFocus(object sender, RoutedEventArgs e) => CommitTypedText();

    private void OnDateKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            CommitTypedText();
        }
    }

    private void CommitTypedText()
    {
        if (TryParseSmartDate(DateTextBox.Text, out var parsed))
        {
            SetDateAndNotify(parsed);
        }
        else
        {
            UpdateDisplay();
        }
    }

    private void OnCalendarFlyoutOpening(object sender, object e)
    {
        _suppressCalendarSync = true;
        try
        {
            PopupCalendar.SelectedDates.Clear();
            var dto = new DateTimeOffset(_date.ToDateTime(TimeOnly.MinValue));
            PopupCalendar.SelectedDates.Add(dto);
            PopupCalendar.SetDisplayDate(dto);
        }
        finally
        {
            _suppressCalendarSync = false;
        }
    }

    private void OnPopupDateSelected(CalendarView sender, CalendarViewSelectedDatesChangedEventArgs args)
    {
        if (_suppressCalendarSync || args.AddedDates.Count == 0)
        {
            return;
        }

        var chosen = DateOnly.FromDateTime(args.AddedDates[0].DateTime);
        SetDateAndNotify(chosen);
        CalendarFlyout.Hide();
    }

    public static bool TryParseSmartDate(string? raw, out DateOnly result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var text = raw.Trim();
        string[] formats = ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "ddMMyyyy"];
        if (DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
        {
            return true;
        }

        // Shorthand dd/MM or dd-MM (defaults to current year)
        var slashShorthand = text.Replace('-', '/');
        if (DateOnly.TryParseExact($"{slashShorthand}/{DateTime.Now.Year}", ["dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
        {
            return true;
        }

        return false;
    }
}
