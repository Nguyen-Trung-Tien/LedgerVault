using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class DashboardPage : Page, IPageShortcutTarget
{
    public DashboardViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;

    public DashboardPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<DashboardViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _privacyMask = App.Services.GetRequiredService<PrivacyMaskService>();
        InitializeComponent();
        ApplyLocalizedText();
        SyncPrivacyMaskButton(_privacyMask.IsMasked);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void OnRefreshShortcut() => _ = ViewModel.InitializeAsync();
    public async void OnQuickNewShortcut()
    {
        if (MainWindow.CurrentInstance is not null)
        {
            await MainWindow.CurrentInstance.ShowQuickTransactionDialogAsync();
        }
    }

    private void OnLanguageChanged(object? sender, string _)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalizedText);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        _privacyMask.MaskChanged -= OnPrivacyMaskChanged;
        _privacyMask.MaskChanged += OnPrivacyMaskChanged;
        ApplyLocalizedText();
        SyncPrivacyMaskButton(_privacyMask.IsMasked);
        await ViewModel.InitializeAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
        _privacyMask.MaskChanged -= OnPrivacyMaskChanged;
    }

    private void OnPrivacyMaskChanged(object? sender, bool isMasked)
    {
        DispatcherQueue.TryEnqueue(() => SyncPrivacyMaskButton(isMasked));
    }

    private void SyncPrivacyMaskButton(bool isMasked)
    {
        PrivacyMaskButton.IsChecked = isMasked;
        PrivacyMaskIcon.Glyph = isMasked ? "\uED1A" : "\uE7B3";
        ToolTipService.SetToolTip(
            PrivacyMaskButton,
            _loc.GetString("TitleBar.PrivacyMaskTooltip", "Ẩn/Hiện số tiền (Ctrl+Shift+M)"));
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Dashboard.Title", "Financial Health Dashboard");
        PageShell.Subtitle = _loc.GetString("Dashboard.Subtitle", "Net Worth, Runway, Cashflow & Actionable Alerts · 100% Local-First");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Refresh");
        QuickAddText.Text = _loc.GetString("Transactions.NewEntry", "New Entry");
        QuickExpenseText.Text = _loc.GetString("QuickTx.Expense", "Chi tiêu");
        QuickIncomeText.Text = _loc.GetString("QuickTx.Income", "Thu nhập");
        QuickTransferText.Text = _loc.GetString("QuickTx.Transfer", "Chuyển khoản");
        QuickWalletText.Text = _loc.GetString("Dashboard.QuickWallet", "Ví mới");
        SyncPrivacyMaskButton(_privacyMask.IsMasked);
        RecoveredNoticeStrip.Title = _loc.GetString("Dashboard.SettingsRecoveredTitle", "Settings Recovered");
        RecoveredNoticeStrip.Message = _loc.GetString("Dashboard.SettingsRecoveredMessage", "Corrupt settings.json was backed up and defaults restored.");

        NetWorthLabel.Text = _loc.GetString("Dashboard.NetWorth", "NET WORTH");
        AssetsLabel.Text = _loc.GetString("Accounts.TotalAssets", "TOTAL ASSETS");
        LiabilitiesLabel.Text = _loc.GetString("Accounts.TotalLiabilities", "TOTAL LIABILITIES");
        IntegrityLabel.Text = _loc.GetString("Dashboard.Integrity", "DB INTEGRITY");
        HealthMetricsTitle.Text = _loc.GetString("Dashboard.HealthMetrics", "Financial Health Ratios");
        RunwayLabel.Text = _loc.GetString("Dashboard.Runway", "EMERGENCY RUNWAY");
        SavingsRateLabel.Text = _loc.GetString("Dashboard.SavingsRate", "SAVINGS RATE");
        DtiLabel.Text = _loc.GetString("Dashboard.Dti", "DEBT-TO-INCOME (DTI)");
        MonthIncomeLabel.Text = _loc.GetString("Dashboard.MonthIncome", "THIS MONTH INCOME");
        MonthExpenseLabel.Text = _loc.GetString("Dashboard.MonthExpense", "THIS MONTH EXPENSE");
        CashflowChartTitle.Text = _loc.GetString("Dashboard.CashflowTrend", "6-Month Cashflow Trend");
        LegendIncomeText.Text = _loc.GetString("Common.Income", "Income");
        LegendExpenseText.Text = _loc.GetString("Common.Expense", "Expense");
        ActionRailTitle.Text = _loc.GetString("Dashboard.ActionRail", "Action Rail");
        IntegrityCheckText.Text = _loc.GetString("Dashboard.IntegrityCheck", "Verify DB");
        ActionRailEmptyText.Text = _loc.GetString("Dashboard.ActionRailEmpty", "All caught up — no overdue bills, budget overruns, or unreconciled entries.");
    }

    private void OnPrivacyMaskClick(object sender, RoutedEventArgs e)
    {
        _privacyMask.SetMasked(PrivacyMaskButton.IsChecked ?? false);
    }

    private async void OnQuickTransactionClick(object sender, RoutedEventArgs e)
    {
        if (MainWindow.CurrentInstance is not null)
        {
            await MainWindow.CurrentInstance.ShowQuickTransactionDialogAsync();
        }
    }

    private async void OnQuickExpenseClick(object sender, RoutedEventArgs e) => await OpenQuickModeAsync(Controls.Shared.QuickTransactionMode.Expense);
    private async void OnQuickIncomeClick(object sender, RoutedEventArgs e) => await OpenQuickModeAsync(Controls.Shared.QuickTransactionMode.Income);
    private async void OnQuickTransferClick(object sender, RoutedEventArgs e) => await OpenQuickModeAsync(Controls.Shared.QuickTransactionMode.Transfer);
    private void OnQuickNewWalletClick(object sender, RoutedEventArgs e) => MainWindow.CurrentInstance?.NavigateToTag("accounts:create");

    private async Task OpenQuickModeAsync(Controls.Shared.QuickTransactionMode mode)
    {
        var dlg = new Controls.Shared.QuickTransactionDialog(mode) { XamlRoot = XamlRoot };
        await dlg.ShowAsync();
        if (dlg.HasSavedAny)
        {
            await ViewModel.InitializeAsync();
        }
    }

    private void OnActionRailItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && !string.IsNullOrWhiteSpace(tag))
        {
            MainWindow.CurrentInstance?.NavigateToTag(tag);
        }
    }

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.InitializeAsync();
    }
}
