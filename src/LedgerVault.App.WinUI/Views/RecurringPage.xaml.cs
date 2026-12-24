using System.Globalization;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Controls.UI;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class RecurringPage : Page, IPageShortcutTarget
{
    public RecurringViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly IVaultService _vaultService;
    private readonly ToastNotificationService _toast;
    private readonly DialogService _dialogService;

    public RecurringPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<RecurringViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        _toast = App.Services.GetRequiredService<ToastNotificationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += async (_, _) =>
        {
            _loc.LanguageChanged -= OnLanguageChanged;
            _loc.LanguageChanged += OnLanguageChanged;
            ApplyLocalizedText();
            await ViewModel.LoadAsync();
        };
        Unloaded += (_, _) => _loc.LanguageChanged -= OnLanguageChanged;
    }

    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();
    public void OnQuickNewShortcut() => OnAddRuleClick(this, new RoutedEventArgs());

    private void OnLanguageChanged(object? sender, string lang) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Recurring", "Định kỳ & Đăng ký");
        PageShell.Subtitle = _loc.GetString("Recurring.Subtitle", "Nhắc lịch hóa đơn định kỳ và ghi sổ kép chỉ với 1 chạm.");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Làm mới");
        AddRuleText.Text = _loc.GetString("Recurring.AddRule", "Thêm lịch định kỳ");
        RulesHeading.Text = _loc.GetString("Recurring.RulesHeading", "Danh sách lịch định kỳ");
        RulesPaginationBar.UnitLabel = _loc.GetString("Recurring.PaginationUnit", "lịch");
        MonthlyCard.Label = _loc.GetString("Recurring.MonthlyTotal", "ƯỚC TÍNH / THÁNG");
        YearlyCard.Label = _loc.GetString("Recurring.YearlyTotal", "ƯỚC TÍNH / NĂM");
        DueCountCard.Label = _loc.GetString("Recurring.DueSoonCount", "QUÁ HẠN / SẮP ĐẾN HẠN");
        CalendarHeading.Text = _loc.GetString("Recurring.CalendarHeading", "Lịch nhắc đến hạn");
        StatePresenter.EmptyTitle = _loc.GetString("Recurring.EmptyTitle", "Chưa có khoản định kỳ nào");
        StatePresenter.EmptyDescription = _loc.GetString("Recurring.EmptyDesc", "Theo dõi tiền nhà, điện nước, đăng ký dịch vụ định kỳ và ghi sổ tự động chỉ với 1 chạm.");
        StatePresenter.EmptyActionText = _loc.GetString("Recurring.AddRule", "Thêm lịch định kỳ");
        UpdateSelectedDaySummary(DateOnly.FromDateTime(DateTime.Now));
    }

    private void OnCalendarDayItemChanging(CalendarView sender, CalendarViewDayItemChangingEventArgs args)
    {
        if (args.InRecycleQueue) return;
        var dateStr = args.Item.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var matching = ViewModel.AllRules.Where(r => string.Equals(r.NextDueDate, dateStr, StringComparison.Ordinal)).ToList();
        if (matching.Count == 0)
        {
            args.Item.SetDensityColors([]);
            return;
        }

        var overdueColor = ThemeService.ResolveColor("Brush.Status.Expense", ActualTheme) ?? Microsoft.UI.Colors.Crimson;
        var accentColor = ThemeService.ResolveColor("Brush.Accent.Signature", ActualTheme) ?? Microsoft.UI.Colors.Goldenrod;
        var colors = matching.Take(5).Select(r =>
            string.Equals(r.DueBucketCode, "Overdue", StringComparison.OrdinalIgnoreCase)
                ? overdueColor
                : accentColor);
        args.Item.SetDensityColors(colors);
    }

    private void OnCalendarSelectedDatesChanged(CalendarView sender, CalendarViewSelectedDatesChangedEventArgs args)
    {
        if (args.AddedDates.Count == 0) return;
        UpdateSelectedDaySummary(DateOnly.FromDateTime(args.AddedDates[0].DateTime));
    }

    private void UpdateSelectedDaySummary(DateOnly day)
    {
        var dateStr = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var matching = ViewModel.AllRules.Where(r => string.Equals(r.NextDueDate, dateStr, StringComparison.Ordinal)).ToList();
        if (matching.Count == 0)
        {
            SelectedDaySummaryText.Text = $"{dateStr}: {_loc.GetString("Recurring.CalendarEmptyDay", "Không có khoản đến hạn.")}";
            return;
        }

        SelectedDaySummaryText.Text = $"{dateStr}: {string.Join(" · ", matching.Select(m => $"{m.Name} ({m.FormattedAmount})"))}";
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();
    private void OnPageChanged(object? sender, int page) => ViewModel.SetPage(page);
    private void OnPageSizeChanged(object? sender, int pageSize) => ViewModel.SetPageSize(pageSize);
    private async void OnPostNowClick(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string id }) await ViewModel.PostNowAsync(id); }
    private async void OnSkipClick(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string id }) await ViewModel.SkipAsync(id); }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id }) return;

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Recurring.DeleteTitle", "Xóa lịch định kỳ?"),
            _loc.GetString("Recurring.DeleteMessage", "Xác nhận xóa lịch định kỳ này? Các giao dịch đã ghi sổ trước đó vẫn được giữ nguyên."),
            DialogVariant.Danger,
            _loc.GetString("Common.Delete", "Xóa"));
        if (ok)
        {
            await ViewModel.DeleteAsync(id);
        }
    }

    private async void OnAddRuleClick(object sender, RoutedEventArgs e)
    {
        var walletAccounts = ViewModel.Accounts
            .Where(a => a.Account.Type is AccountType.Asset or AccountType.Liability)
            .ToList();

        if (walletAccounts.Count == 0)
        {
            _toast.ShowWarning(
                _loc.GetString("Recurring.NeedAccountTitle", "Chưa có tài khoản / ví"),
                _loc.GetString("Recurring.NeedAccountMessage", "Vui lòng tạo ít nhất 1 tài khoản ở mục Tài khoản & Ví trước khi thêm lịch định kỳ."));
            return;
        }

        var inlineError = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false, IsOpen = false };
        var nameBox = new TextBox { Header = "Tên khoản định kỳ", PlaceholderText = "Tiền nhà / Internet / Netflix..." };
        var amountInput = new CurrencyInput { Header = "Số tiền", CurrencyCode = walletAccounts[0].Account.Currency };

        var freqOptions = new List<FreqOption>
        {
            new(RecurringFrequency.Monthly, _loc.GetString("Recurring.Freq.Monthly", "Hằng tháng")),
            new(RecurringFrequency.Weekly, _loc.GetString("Recurring.Freq.Weekly", "Hằng tuần")),
            new(RecurringFrequency.Quarterly, _loc.GetString("Recurring.Freq.Quarterly", "Hằng quý")),
            new(RecurringFrequency.Yearly, _loc.GetString("Recurring.Freq.Yearly", "Hằng năm"))
        };
        var freqCombo = new ComboBox
        {
            Header = "Chu kỳ lặp",
            ItemsSource = freqOptions,
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var duePicker = new CalendarDatePicker
        {
            Header = "Ngày đến hạn tiếp theo",
            Date = DateTimeOffset.Now,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var fromCombo = new ComboBox
        {
            Header = "Thanh toán từ tài khoản",
            ItemsSource = walletAccounts,
            DisplayMemberPath = "Account.Name",
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        fromCombo.SelectionChanged += (_, _) =>
        {
            if (fromCombo.SelectedItem is AccountSummary acc)
            {
                amountInput.CurrencyCode = acc.Account.Currency;
            }
        };

        var toAccountItems = new List<TargetAccountChoice>
        {
            new(null, "Tự động ghi vào Chi tiêu (mặc định)")
        };
        foreach (var acc in ViewModel.Accounts)
        {
            toAccountItems.Add(new(acc, $"{acc.Account.Name} ({acc.Account.Currency})"));
        }

        var toCombo = new ComboBox
        {
            Header = "Tài khoản nhận / đối ứng",
            ItemsSource = toAccountItems,
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 340, MaxWidth = 440 };
        panel.Children.Add(inlineError);
        panel.Children.Add(nameBox);
        panel.Children.Add(amountInput);
        panel.Children.Add(freqCombo);
        panel.Children.Add(duePicker);
        panel.Children.Add(fromCombo);
        panel.Children.Add(toCombo);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Recurring.AddRule", "Thêm lịch định kỳ"),
            Content = new ScrollViewer { Content = panel, MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = _loc.GetString("Common.Save", "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        dlg.PrimaryButtonClick += async (_, args) =>
        {
            inlineError.IsOpen = false;
            var name = nameBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                args.Cancel = true;
                inlineError.Message = "Vui lòng nhập tên khoản định kỳ.";
                inlineError.IsOpen = true;
                return;
            }

            if (!amountInput.TryParseMinor(out var amountMinor) || amountMinor <= 0)
            {
                args.Cancel = true;
                inlineError.Message = "Số tiền phải lớn hơn 0.";
                inlineError.IsOpen = true;
                return;
            }

            if (fromCombo.SelectedItem is not AccountSummary fromAcc)
            {
                args.Cancel = true;
                inlineError.Message = "Vui lòng chọn tài khoản thanh toán.";
                inlineError.IsOpen = true;
                return;
            }

            var deferral = args.GetDeferral();
            try
            {
                var toAccountId = (toCombo.SelectedItem as TargetAccountChoice)?.Account?.Account.Id
                    ?? await ViewModel.EnsureExpenseOffsetAccountIdAsync(fromAcc.Account.Currency);

                if (string.IsNullOrWhiteSpace(toAccountId))
                {
                    args.Cancel = true;
                    inlineError.Message = "Không thể tạo tài khoản Chi tiêu đối ứng.";
                    inlineError.IsOpen = true;
                    return;
                }

                if (string.Equals(fromAcc.Account.Id, toAccountId, StringComparison.Ordinal))
                {
                    args.Cancel = true;
                    inlineError.Message = "Tài khoản thanh toán và tài khoản nhận phải khác nhau.";
                    inlineError.IsOpen = true;
                    return;
                }

                var dueDate = DateOnly.FromDateTime((duePicker.Date ?? DateTimeOffset.Now).DateTime);
                var freq = (freqCombo.SelectedItem as FreqOption)?.Value ?? RecurringFrequency.Monthly;
                var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

                var ok = await ViewModel.SaveRuleAsync(new SaveRecurringRuleRequest(
                    vaultId,
                    null,
                    name,
                    freq,
                    1,
                    dueDate.Day,
                    dueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    3,
                    amountMinor,
                    fromAcc.Account.Currency,
                    fromAcc.Account.Id,
                    toAccountId,
                    null,
                    true));

                if (!ok)
                {
                    args.Cancel = true;
                    inlineError.Message = "Lưu lịch định kỳ thất bại. Vui lòng thử lại.";
                    inlineError.IsOpen = true;
                }
            }
            finally
            {
                deferral.Complete();
            }
        };

        await dlg.ShowAsync();
    }

    private sealed record FreqOption(RecurringFrequency Value, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record TargetAccountChoice(AccountSummary? Account, string Label)
    {
        public override string ToString() => Label;
    }
}
