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
        var limitInput = new Controls.UI.CurrencyInput { Header = isEn ? "Credit Limit" : "Hạn mức tín dụng", CurrencyCode = ViewModel.BaseCurrency };
        var aprBox = new Controls.UI.SmartNumberInput { Header = _loc.GetString("Debts.Dialog.Apr", "Lãi suất năm (%)"), Minimum = 0, Maximum = 100, Step = 0.5m, DefaultValue = 24, Value = 24, Suffix = "%" };
        aprBox.SetPresets(12, 18, 24, 30);
        var minPayInput = new Controls.UI.CurrencyInput { Header = isEn ? "Minimum Monthly Payment" : "Thanh toán tối thiểu / tháng", CurrencyCode = ViewModel.BaseCurrency };

        var stmtBox = new Controls.UI.SmartNumberInput { Header = isEn ? "Statement Day (1-31)" : "Ngày chốt sao kê (1-31)", Minimum = 1, Maximum = 31, DefaultValue = 20, IsInteger = true, Value = 20 };
        var dueBox = new Controls.UI.SmartNumberInput { Header = isEn ? "Due Day (1-31)" : "Ngày đến hạn thanh toán (1-31)", Minimum = 1, Maximum = 31, DefaultValue = 5, IsInteger = true, Value = 5 };

        // UI-P0-07: Sync currency & prefill existing debt profile (preserving installment progress so re-configuring never wipes installments!)
        int preservedTotalInst = 0;
        int preservedPaidInst = 0;
        void PrefillFromSelectedAccount()
        {
            if (accCombo.SelectedItem is not AccountSummary selectedAcc)
            {
                return;
            }

            var cur = selectedAcc.Account.Currency;
            limitInput.CurrencyCode = cur;
            minPayInput.CurrencyCode = cur;
            var existing = ViewModel.Debts.FirstOrDefault(d => string.Equals(d.AccountId, selectedAcc.Account.Id, StringComparison.Ordinal));
            if (existing is not null)
            {
                limitInput.SetMinorValue(existing.RawLimitMinor);
                minPayInput.SetMinorValue(existing.RawMinPaymentMinor);
                aprBox.Value = existing.RawAprPercent;
                stmtBox.Value = existing.RawStatementDay;
                dueBox.Value = existing.RawDueDay;
                preservedTotalInst = existing.RawTotalInstallments;
                preservedPaidInst = existing.RawPaidInstallments;
            }
            else
            {
                var isUsd = string.Equals(cur, "USD", StringComparison.OrdinalIgnoreCase);
                limitInput.SetMinorValue(isUsd ? 300_000 : 30_000_000);
                minPayInput.SetMinorValue(isUsd ? 15_000 : 1_500_000);
                aprBox.Value = 24m;
                stmtBox.Value = 20;
                dueBox.Value = 5;
                preservedTotalInst = 0;
                preservedPaidInst = 0;
            }
        }
        PrefillFromSelectedAccount();
        accCombo.SelectionChanged += (_, _) => PrefillFromSelectedAccount();

        var panel = new StackPanel { Spacing = 8, MinWidth = 540, MaxWidth = 620 };
        panel.Children.Add(accCombo);
        panel.Children.Add(DialogService.CreateTwoColumnRow(limitInput, minPayInput));
        panel.Children.Add(DialogService.CreateTwoColumnRow(aprBox, stmtBox));
        panel.Children.Add(dueBox);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Debts.Configure", isEn ? "Configure Debt Profile" : "Cấu hình Thẻ & Khoản nợ"),
            Content = DialogService.WrapInAdaptiveScroll(panel, XamlRoot),
            PrimaryButtonText = _loc.GetString("Common.Save", isEn ? "Save" : "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", isEn ? "Cancel" : "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg, DialogSize.Medium);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && accCombo.SelectedItem is AccountSummary acc)
        {
            limitInput.TryParseMinor(out var limitMinor);
            minPayInput.TryParseMinor(out var minPayMinor);
            var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            await ViewModel.SaveProfileAsync(new UpsertDebtProfileRequest(
                vaultId, acc.Account.Id,
                Math.Max(0, limitMinor),
                Math.Clamp(stmtBox.IntValue, 1, 31),
                Math.Clamp(dueBox.IntValue, 1, 31),
                aprBox.Value,
                Math.Max(0, minPayMinor),
                TotalInstallments: preservedTotalInst,
                PaidInstallments: preservedPaidInst));
        }
    }

    private async void OnEditDebtClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DebtDisplayItem debt }) return;
        var isEn = string.Equals(_loc.CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);

        var limitInput = new Controls.UI.CurrencyInput { Header = _loc.GetString("Debts.Dialog.CreditLimit", "Hạn mức tín dụng"), CurrencyCode = debt.Currency };
        limitInput.SetMinorValue(debt.RawLimitMinor);

        var aprBox = new Controls.UI.SmartNumberInput { Header = _loc.GetString("Debts.Dialog.Apr", "Lãi suất năm (%)"), Minimum = 0, Maximum = 100, Step = 0.5m, DefaultValue = 0, Value = debt.RawAprPercent, Suffix = "%" };
        aprBox.SetPresets(12, 18, 24, 30);
        var minPayInput = new Controls.UI.CurrencyInput { Header = _loc.GetString("Debts.Dialog.MinPayment", "Thanh toán tối thiểu / tháng"), CurrencyCode = debt.Currency };
        minPayInput.SetMinorValue(debt.RawMinPaymentMinor);

        var stmtBox = new Controls.UI.SmartNumberInput { Header = _loc.GetString("Debts.Dialog.StatementDay", "Ngày chốt sao kê (1-31)"), Minimum = 1, Maximum = 31, DefaultValue = 20, IsInteger = true, Value = debt.RawStatementDay };
        var dueBox = new Controls.UI.SmartNumberInput { Header = _loc.GetString("Debts.Dialog.DueDay", "Ngày đến hạn thanh toán (1-31)"), Minimum = 1, Maximum = 31, DefaultValue = 5, IsInteger = true, Value = debt.RawDueDay };
        var totalInstBox = new Controls.UI.SmartNumberInput { Header = _loc.GetString("Debts.Dialog.TotalInstallments", "Tổng số kỳ trả góp (0 = không)"), Minimum = 0, Maximum = 360, DefaultValue = 0, IsInteger = true, Value = debt.RawTotalInstallments, Suffix = "kỳ" };
        totalInstBox.SetPresets(0, 6, 12, 24);
        var paidInstBox = new Controls.UI.SmartNumberInput { Header = _loc.GetString("Debts.Dialog.PaidInstallments", "Số kỳ đã trả"), Minimum = 0, Maximum = 360, DefaultValue = 0, IsInteger = true, Value = debt.RawPaidInstallments, Suffix = "kỳ" };

        var panel = new StackPanel { Spacing = 8, MinWidth = 540, MaxWidth = 620 };
        panel.Children.Add(DialogService.CreateTwoColumnRow(limitInput, minPayInput));
        panel.Children.Add(DialogService.CreateTwoColumnRow(aprBox, stmtBox));
        panel.Children.Add(DialogService.CreateTwoColumnRow(dueBox, totalInstBox));
        panel.Children.Add(paidInstBox);

        var dlg = new ContentDialog
        {
            Title = _loc.Format("Debts.EditTitle", "Sửa cấu hình — {0}", debt.AccountName),
            Content = DialogService.WrapInAdaptiveScroll(panel, XamlRoot),
            PrimaryButtonText = _loc.GetString("Common.Save", isEn ? "Save" : "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", isEn ? "Cancel" : "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg, DialogSize.Medium);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            limitInput.TryParseMinor(out var limitMinor);
            minPayInput.TryParseMinor(out var minPayMinor);
            var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            await ViewModel.SaveProfileAsync(new UpsertDebtProfileRequest(
                vaultId, debt.AccountId,
                Math.Max(0, limitMinor),
                Math.Clamp(stmtBox.IntValue, 1, 31),
                Math.Clamp(dueBox.IntValue, 1, 31),
                aprBox.Value,
                Math.Max(0, minPayMinor),
                Math.Max(0, totalInstBox.IntValue),
                Math.Max(0, paidInstBox.IntValue)));
        }
    }

    private async void OnPayDebtClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DebtDisplayItem debt }) return;
        var wallets = ViewModel.PaymentAccounts
            .Where(a => string.Equals(a.Account.Currency, debt.Currency, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (wallets.Count == 0)
        {
            await _dialogService.ConfirmAsync(
                XamlRoot,
                _loc.GetString("Debts.NoPaymentWalletTitle", "Chưa có ví thanh toán"),
                _loc.Format("Debts.NoPaymentWalletMsg", "Vui lòng tạo ít nhất 1 ví tài sản cùng tiền tệ ({0}).", debt.Currency),
                DialogVariant.Standard,
                _loc.GetString("Common.Close", "Đóng"));
            return;
        }

        var walletCombo = new ComboBox
        {
            Header = _loc.GetString("Debts.PayDialog.FromWallet", "Thanh toán từ ví"),
            ItemsSource = wallets,
            DisplayMemberPath = "Account.Name",
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var principalInput = new Controls.UI.CurrencyInput { Header = _loc.GetString("Debts.PayDialog.Principal", "Số tiền gốc"), CurrencyCode = debt.Currency };
        principalInput.SetMinorValue(Math.Max(0, Math.Min(debt.RawBalanceMinor, debt.RawMinPaymentMinor > 0 ? debt.RawMinPaymentMinor : debt.RawBalanceMinor)));
        var interestInput = new Controls.UI.CurrencyInput { Header = _loc.GetString("Debts.PayDialog.Interest", "Lãi / phí (tùy chọn)"), CurrencyCode = debt.Currency };
        var datePicker = new Controls.UI.SmartDateInput { Header = _loc.GetString("QuickTx.Date", "Ngày thanh toán"), Date = DateOnly.FromDateTime(DateTime.Now) };
        var incInstCheck = new CheckBox
        {
            Content = _loc.GetString("Debts.PayDialog.IncrementInstallment", "Đánh dấu hoàn thành +1 kỳ trả góp"),
            IsChecked = debt.RawTotalInstallments > 0 && debt.RawPaidInstallments < debt.RawTotalInstallments,
            Visibility = debt.RawTotalInstallments > 0 ? Visibility.Visible : Visibility.Collapsed
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 540, MaxWidth = 620 };
        panel.Children.Add(DialogService.CreateTwoColumnRow(walletCombo, datePicker));
        panel.Children.Add(DialogService.CreateTwoColumnRow(principalInput, interestInput));
        panel.Children.Add(incInstCheck);

        var dlg = new ContentDialog
        {
            Title = _loc.Format("Debts.PayDialog.Title", "Thanh toán — {0}", debt.AccountName),
            Content = DialogService.WrapInAdaptiveScroll(panel, XamlRoot),
            PrimaryButtonText = _loc.GetString("Debts.PayAction", "Thanh toán"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg, DialogSize.Medium);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && walletCombo.SelectedItem is AccountSummary payWallet
            && principalInput.TryParseMinor(out var principalMinor) && principalMinor > 0)
        {
            interestInput.TryParseMinor(out var interestMinor);
            var entryDate = datePicker.IsoDate;
            var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            await ViewModel.RecordPaymentAsync(new RecordDebtPaymentRequest(
                VaultId: vaultId,
                DebtAccountId: debt.AccountId,
                PaymentAccountId: payWallet.Account.Id,
                PrincipalMinor: principalMinor,
                InterestMinor: Math.Max(0, interestMinor),
                Currency: debt.Currency,
                EntryDate: entryDate,
                IncrementInstallment: incInstCheck.IsChecked == true,
                Notes: _loc.Format("Debts.PayDialog.NotePrefix", "Thanh toán {0}", debt.AccountName)));
        }
    }
}
