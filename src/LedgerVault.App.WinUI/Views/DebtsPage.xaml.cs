using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class DebtsPage : Page, IPageShortcutTarget
{
    public DebtsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly IVaultService _vaultService;
    private readonly DialogService _dialogService;

    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();

    public DebtsPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<DebtsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();
        ExtraPaymentBox.SetMinorValue(ViewModel.ExtraMonthlyPaymentMinor);
        ApplyLocalizedText();
        Loaded += async (_, _) =>
        {
            _loc.LanguageChanged -= OnLanguageChanged;
            _loc.LanguageChanged += OnLanguageChanged;
            ApplyLocalizedText();
            await ViewModel.LoadAsync();
        };
        Unloaded += OnUnloaded;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Debts", "Cards, Installments & Debt Manager");
        PageShell.Subtitle = _loc.GetString("Debts.Subtitle", "Track credit card statement/due dates, installments, and Snowball vs Avalanche payoff.");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Refresh");
        ConfigureDebtText.Text = _loc.GetString("Debts.Configure", "Configure Profile");
        TotalDebtCard.Label = _loc.GetString("Debts.TotalDebt", "TOTAL DEBT");
        MinPayCard.Label = _loc.GetString("Debts.MinPayment", "MONTHLY MINIMUMS");
        DebtsListHeading.Text = _loc.GetString("Debts.ListHeading", "Credit Cards & Loans");
        SimulatorHeading.Text = _loc.GetString("Debts.SimulatorHeading", "Snowball vs Avalanche Simulator");
        ExtraPaymentBox.Header = _loc.GetString("Debts.ExtraPayment", "Extra Monthly Payment");
        SimulateBtnText.Text = _loc.GetString("Debts.Simulate", "Recalculate");
        SnowballCard.Label = _loc.GetString("Debts.SnowballLabel", "SNOWBALL (TRẢ NỢ NHỎ TRƯỚC)");
        AvalancheCard.Label = _loc.GetString("Debts.AvalancheLabel", "AVALANCHE (TRẢ LÃI CAO TRƯỚC)");
        SavingsCard.Label = _loc.GetString("Debts.InterestSaved", "INTEREST SAVED BY AVALANCHE");
        StatePresenter.EmptyTitle = _loc.GetString("Debts.EmptyTitle", "Chưa có thẻ tín dụng hoặc hồ sơ nợ");
        StatePresenter.EmptyDescription = _loc.GetString("Debts.EmptyDesc", "Cấu hình thẻ tín dụng hoặc khoản vay để theo dõi ngày sao kê, hạn thanh toán và mô phỏng Snowball vs Avalanche.");
        StatePresenter.EmptyActionText = _loc.GetString("Debts.Configure", "Configure Profile");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();

    private void OnExtraPaymentChanged(object? sender, long? amountMinor)
    {
        ViewModel.ExtraMonthlyPaymentMinor = Math.Max(0L, amountMinor ?? 0L);
    }

    private async void OnDeleteDebtProfileClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DebtDisplayItem debt })
        {
            return;
        }

        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Debts.DeleteProfileTitle", "Xóa cấu hình hồ sơ nợ?"),
            string.Format(
                _loc.GetString("Debts.DeleteProfileMessage", "Xóa cấu hình lãi suất, hạn mức và ngày chốt sao kê của \"{0}\"? Tài khoản và lịch sử giao dịch vẫn được giữ nguyên."),
                debt.AccountName),
            DialogVariant.Danger);

        if (confirmed)
        {
            await ViewModel.DeleteProfileAsync(debt.AccountId);
        }
    }

    private async void OnConfigureDebtClick(object sender, RoutedEventArgs e)
    {
        var isEn = string.Equals(_loc.CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);
        if (ViewModel.AllAccounts.Count == 0)
        {
            await _dialogService.ConfirmAsync(
                XamlRoot,
                isEn ? "No accounts yet" : "Chưa có tài khoản / ví",
                isEn ? "Create a credit card or loan account in Accounts & Wallets first." : "Vui lòng tạo ít nhất 1 thẻ tín dụng hoặc khoản vay ở mục Tài khoản & Ví trước.",
                DialogVariant.Standard,
                _loc.GetString("Common.Close", isEn ? "Close" : "Đóng"));
            return;
        }

        var accCombo = new ComboBox
        {
            Header = isEn ? "Account / Card" : "Tài khoản / Thẻ",
            ItemsSource = ViewModel.AllAccounts,
            DisplayMemberPath = "Account.Name",
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var limitInput = new Controls.UI.CurrencyInput { Header = isEn ? "Credit Limit" : "Hạn mức tín dụng", CurrencyCode = "VND" };
        limitInput.SetMinorValue(30_000_000);

        var aprBox = new NumberBox { Header = isEn ? "Annual Interest Rate (%)" : "Lãi suất năm (%)", Minimum = 0, Maximum = 100, Value = 24 };
        var minPayInput = new Controls.UI.CurrencyInput { Header = isEn ? "Minimum Monthly Payment" : "Thanh toán tối thiểu / tháng", CurrencyCode = "VND" };
        minPayInput.SetMinorValue(1_500_000);

        var stmtBox = new NumberBox { Header = isEn ? "Statement Day (1-28)" : "Ngày chốt sao kê (1-28)", Minimum = 1, Maximum = 28, Value = 20 };
        var dueBox = new NumberBox { Header = isEn ? "Due Day (1-28)" : "Ngày đến hạn thanh toán (1-28)", Minimum = 1, Maximum = 28, Value = 5 };

        var panel = new StackPanel { Spacing = 8, MinWidth = 360 };
        panel.Children.Add(accCombo);
        panel.Children.Add(limitInput);
        panel.Children.Add(aprBox);
        panel.Children.Add(minPayInput);
        panel.Children.Add(stmtBox);
        panel.Children.Add(dueBox);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Debts.Configure", isEn ? "Configure Debt Profile" : "Cấu hình Thẻ & Khoản nợ"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", isEn ? "Save" : "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", isEn ? "Cancel" : "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && accCombo.SelectedItem is AccountSummary acc)
        {
            limitInput.TryParseMinor(out var limitMinor);
            minPayInput.TryParseMinor(out var minPayMinor);
            var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            await ViewModel.SaveProfileAsync(new UpsertDebtProfileRequest(
                vaultId, acc.Account.Id,
                Math.Max(0, limitMinor),
                (int)Math.Round(stmtBox.Value),
                (int)Math.Round(dueBox.Value),
                (decimal)aprBox.Value,
                Math.Max(0, minPayMinor)));
        }
    }
}
