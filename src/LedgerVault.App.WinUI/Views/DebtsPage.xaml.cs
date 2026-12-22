using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class DebtsPage : Page
{
    public DebtsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly IVaultService _vaultService;
    private readonly DialogService _dialogService;

    public DebtsPage()
    {
        ViewModel = App.Services.GetRequiredService<DebtsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += async (_, _) => await ViewModel.LoadAsync();
    }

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
        SnowballCard.Label = "SNOWBALL (SMALLEST BALANCE FIRST)";
        AvalancheCard.Label = "AVALANCHE (HIGHEST APR FIRST)";
        SavingsCard.Label = _loc.GetString("Debts.InterestSaved", "INTEREST SAVED BY AVALANCHE");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();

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
        if (ViewModel.AllAccounts.Count == 0) return;

        var accCombo = new ComboBox { Header = "Account", ItemsSource = ViewModel.AllAccounts, DisplayMemberPath = "Account.Name", SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var limitBox = new NumberBox { Header = "Credit Limit", Minimum = 0, Value = 30_000_000 };
        var aprBox = new NumberBox { Header = "Annual Interest Rate (%)", Minimum = 0, Maximum = 100, Value = 24 };
        var minPayBox = new NumberBox { Header = "Minimum Monthly Payment", Minimum = 0, Value = 1_500_000 };
        var stmtBox = new NumberBox { Header = "Statement Day (1-28)", Minimum = 1, Maximum = 28, Value = 20 };
        var dueBox = new NumberBox { Header = "Due Day (1-28)", Minimum = 1, Maximum = 28, Value = 5 };

        var panel = new StackPanel { Spacing = 8, MinWidth = 360 };
        panel.Children.Add(accCombo);
        panel.Children.Add(limitBox);
        panel.Children.Add(aprBox);
        panel.Children.Add(minPayBox);
        panel.Children.Add(stmtBox);
        panel.Children.Add(dueBox);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Debts.Configure", "Configure Debt Profile"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Save"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && accCombo.SelectedItem is AccountSummary acc)
        {
            var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            await ViewModel.SaveProfileAsync(new UpsertDebtProfileRequest(
                vaultId, acc.Account.Id,
                (long)Math.Round(limitBox.Value),
                (int)Math.Round(stmtBox.Value),
                (int)Math.Round(dueBox.Value),
                (decimal)aprBox.Value,
                (long)Math.Round(minPayBox.Value)));
        }
    }
}
