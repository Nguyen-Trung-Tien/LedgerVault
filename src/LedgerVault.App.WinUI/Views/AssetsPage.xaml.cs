using System.Globalization;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class AssetsPage : Page, IPageShortcutTarget
{
    public AssetsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;

    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();

    public AssetsPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<AssetsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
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
        Unloaded += OnUnloaded;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Assets", "Net Worth & Asset Tracker");
        PageShell.Subtitle = _loc.GetString("Assets.Subtitle", "Portfolio allocation, manual gold/stock price updates, and unrealized P&L.");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Refresh");
        AllocationHeading.Text = _loc.GetString("Assets.AllocationHeading", "Asset Class Allocation");
        TotalAssetsCard.Label = _loc.GetString("Assets.TotalPortfolio", "TOTAL PORTFOLIO VALUE");
        PnlCard.Label = _loc.GetString("Assets.UnrealizedPnl", "UNREALIZED P&L");
        ExpectedInterestCard.Label = _loc.GetString("Savings.ExpectedInterestKpi", "LÃI TIẾT KIỆM DỰ KIẾN");
        HoldingsHeading.Text = _loc.GetString("Assets.HoldingsHeading", "Holdings & Valuations");
        StatePresenter.EmptyTitle = _loc.GetString("Assets.EmptyTitle", "Chưa có tài sản nào");
        StatePresenter.EmptyDescription = _loc.GetString("Assets.EmptyDesc", "Tạo tài khoản tiền mặt, ngân hàng, tiết kiệm, vàng hoặc đầu tư để theo dõi tỷ trọng và lãi/lỗ.");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();

    private async void OnUpdateValuationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AssetHoldingDisplayItem holding }) return;
        // UI-P0-08: Prefill existing Quantity & UnitPrice so updating price never resets quantity back to 1
        var initialQty = holding.RawQuantity > 0m ? holding.RawQuantity : 1m;
        var qtyBox = new Controls.UI.SmartNumberInput
        {
            Header = _loc.GetString("Assets.Dialog.Quantity", "Số lượng nắm giữ"),
            Minimum = 0.0001m,
            Maximum = 1_000_000m,
            Step = 1m,
            DefaultValue = initialQty,
            Value = initialQty
        };
        var priceInput = new Controls.UI.CurrencyInput
        {
            Header = _loc.GetString("Assets.Dialog.UnitPrice", "Đơn giá thị trường hiện tại"),
            CurrencyCode = holding.Currency,
            ShowQuickChips = true
        };
        var defaultPrice = string.Equals(holding.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? 100_00L : 1_000_000L;
        priceInput.SetMinorValue(holding.RawUnitPriceMinor > 0 ? holding.RawUnitPriceMinor : defaultPrice);

        var panel = new StackPanel { Spacing = 8, MinWidth = 340 };
        panel.Children.Add(qtyBox);
        panel.Children.Add(priceInput);

        var dlg = new ContentDialog
        {
            Title = _loc.Format("Assets.Dialog.UpdateTitle", "Cập nhật giá thị trường — {0}", holding.AccountName),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && qtyBox.Value > 0m
            && priceInput.TryParseMinor(out var unitPriceMinor) && unitPriceMinor >= 0)
        {
            await ViewModel.UpdateValuationAsync(holding.AccountId, qtyBox.Value, unitPriceMinor);
        }
    }

    private async void OnDeleteValuationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AssetHoldingDisplayItem holding })
        {
            return;
        }

        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Assets.DeleteValuationTitle", "Xóa định giá thủ công?"),
            string.Format(
                _loc.GetString("Assets.DeleteValuationMessage", "Xóa toàn bộ lịch sử định giá thủ công của \"{0}\" để quay về giá trị sổ sách gốc?"),
                holding.AccountName),
            DialogVariant.Danger);

        if (confirmed)
        {
            await ViewModel.DeleteValuationsAsync(holding.AccountId);
        }
    }

    private async void OnConfigureSavingsClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AssetHoldingDisplayItem holding }) return;
        var sp = holding.SavingsProfile;

        var rateBox = new Controls.UI.SmartNumberInput { Header = _loc.GetString("Savings.Dialog.AnnualRate", "Lãi suất năm (%/năm)"), Minimum = 0, Maximum = 100, Step = 0.1m, DefaultValue = 6, Value = sp is not null ? sp.AnnualRatePercent : 6, Suffix = "%" };
        rateBox.SetPresets(4.5m, 5.5m, 6m, 7m);
        var termBox = new Controls.UI.SmartNumberInput { Header = _loc.GetString("Savings.Dialog.TermMonths", "Kỳ hạn (tháng, 0 = không kỳ hạn)"), Minimum = 0, Maximum = 120, DefaultValue = 6, IsInteger = true, Value = sp?.TermMonths ?? 6, Suffix = "T" };
        termBox.SetPresets(1, 3, 6, 12, 24);
        var startPicker = new Controls.UI.SmartDateInput
        {
            Header = _loc.GetString("Savings.Dialog.StartDate", "Ngày gửi"),
            Date = sp is not null && DateOnly.TryParseExact(sp.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sd) ? sd : DateOnly.FromDateTime(DateTime.Now)
        };
        var rolloverCombo = new ComboBox
        {
            Header = _loc.GetString("Savings.Dialog.RolloverMode", "Hình thức tái tục"),
            ItemsSource = new[]
            {
                _loc.GetString("Savings.Rollover.None", "Không tái tục (rút gốc + lãi)"),
                _loc.GetString("Savings.Rollover.PrincipalOnly", "Tái tục gốc (rút lãi)"),
                _loc.GetString("Savings.Rollover.PrincipalAndInterest", "Tái tục gốc + lãi")
            },
            SelectedIndex = sp?.RolloverMode switch
            {
                SavingsRolloverMode.PrincipalOnly => 1,
                SavingsRolloverMode.PrincipalAndInterest => 2,
                _ => 0
            },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var earlyRateBox = new Controls.UI.SmartNumberInput { Header = _loc.GetString("Savings.Dialog.EarlyRate", "Lãi suất rút trước hạn (%/năm)"), Minimum = 0, Maximum = 100, Step = 0.1m, DefaultValue = 0.1m, Value = sp is not null ? sp.EarlyRatePercent : 0.1m, Suffix = "%" };

        var panel = new StackPanel { Spacing = 8, MinWidth = 540, MaxWidth = 620 };
        panel.Children.Add(DialogService.CreateTwoColumnRow(rateBox, earlyRateBox));
        panel.Children.Add(DialogService.CreateTwoColumnRow(termBox, startPicker));
        panel.Children.Add(rolloverCombo);

        var dlg = new ContentDialog
        {
            Title = _loc.Format("Savings.ConfigureTitle", "Cấu hình sổ — {0}", holding.AccountName),
            Content = DialogService.WrapInAdaptiveScroll(panel, XamlRoot),
            PrimaryButtonText = _loc.GetString("Common.Save", "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg, DialogSize.Medium);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            var vaultSvc = App.Services.GetRequiredService<IVaultService>();
            var vaultId = string.IsNullOrWhiteSpace(vaultSvc.ActiveVaultId) ? "default" : vaultSvc.ActiveVaultId;
            var startDate = startPicker.IsoDate;
            var rollover = rolloverCombo.SelectedIndex switch
            {
                1 => SavingsRolloverMode.PrincipalOnly,
                2 => SavingsRolloverMode.PrincipalAndInterest,
                _ => SavingsRolloverMode.None
            };

            await ViewModel.UpsertSavingsProfileAsync(new UpsertSavingsProfileRequest(
                vaultId,
                holding.AccountId,
                Math.Max(0L, sp?.PrincipalMinor > 0 ? sp.PrincipalMinor : holding.RawBookValueMinor),
                rateBox.Value,
                earlyRateBox.Value,
                termBox.IntValue,
                startDate,
                rollover));
        }
    }

    private async void OnSettleSavingsClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AssetHoldingDisplayItem holding }) return;
        var sp = holding.SavingsProfile;
        var vaultSvc = App.Services.GetRequiredService<IVaultService>();
        var accountSvc = App.Services.GetRequiredService<IAccountService>();
        var vaultId = string.IsNullOrWhiteSpace(vaultSvc.ActiveVaultId) ? "default" : vaultSvc.ActiveVaultId;

        var accRes = await accountSvc.ListAccountsAsync(vaultId);
        var payoutWallets = (accRes.Value ?? [])
            .Where(a => a.Account.Type == AccountType.Asset
                && !string.Equals(a.Account.Id, holding.AccountId, StringComparison.Ordinal)
                && string.Equals(a.Account.Currency, holding.Currency, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var modeCombo = new ComboBox
        {
            Header = _loc.GetString("Savings.Settle.Mode", "Hình thức xử lý"),
            ItemsSource = new[]
            {
                _loc.GetString("Savings.Settle.Withdraw", "Đáo hạn — Rút gốc + lãi về ví"),
                _loc.GetString("Savings.Settle.RolloverPrincipal", "Đáo hạn — Tái tục gốc, rút lãi"),
                _loc.GetString("Savings.Settle.RolloverBoth", "Đáo hạn — Tái tục gốc + lãi"),
                _loc.GetString("Savings.Settle.Early", "Tất toán trước hạn")
            },
            SelectedIndex = sp?.RolloverMode switch
            {
                SavingsRolloverMode.PrincipalOnly => 1,
                SavingsRolloverMode.PrincipalAndInterest => 2,
                _ => 0
            },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var payoutCombo = new ComboBox
        {
            Header = _loc.GetString("Savings.Settle.PayoutWallet", "Ví nhận tiền"),
            ItemsSource = payoutWallets,
            DisplayMemberPath = "Account.Name",
            SelectedIndex = payoutWallets.Count > 0 ? 0 : -1,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var datePicker = new Controls.UI.SmartDateInput
        {
            Header = _loc.GetString("Savings.Settle.Date", "Ngày thực hiện"),
            Date = DateOnly.FromDateTime(DateTime.Now)
        };

        var interestInput = new Controls.UI.CurrencyInput
        {
            Header = _loc.GetString("Savings.Settle.ActualInterest", "Tiền lãi thực nhận"),
            CurrencyCode = holding.Currency
        };

        void UpdateSuggestedInterest()
        {
            var isRolloverBoth = modeCombo.SelectedIndex == 2;
            payoutCombo.Visibility = isRolloverBoth ? Visibility.Collapsed : Visibility.Visible;
            if (sp is null) return;
            var principal = sp.PrincipalMinor > 0 ? sp.PrincipalMinor : Math.Max(0L, holding.RawBookValueMinor);
            var settleDate = datePicker.Date;
            if (modeCombo.SelectedIndex == 3 && DateOnly.TryParseExact(sp.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sd))
            {
                var elapsedDays = Math.Max(0, settleDate.DayNumber - sd.DayNumber);
                interestInput.SetMinorValue(ViewModel.CalculateMaturityInterest(principal, sp.EarlyRatePercent, elapsedDays));
            }
            else if (sp.ExpectedInterestMinor > 0)
            {
                interestInput.SetMinorValue(sp.ExpectedInterestMinor);
            }
        }

        modeCombo.SelectionChanged += (_, _) => UpdateSuggestedInterest();
        datePicker.DateChanged += (_, _) => UpdateSuggestedInterest();
        UpdateSuggestedInterest();

        var notesBox = new TextBox { Header = _loc.GetString("QuickTx.Notes", "Ghi chú (tùy chọn)") };

        var panel = new StackPanel { Spacing = 8, MinWidth = 540, MaxWidth = 620 };
        panel.Children.Add(DialogService.CreateTwoColumnRow(modeCombo, payoutCombo));
        panel.Children.Add(DialogService.CreateTwoColumnRow(datePicker, interestInput));
        panel.Children.Add(notesBox);

        var dlg = new ContentDialog
        {
            Title = _loc.Format("Savings.Settle.Title", "Đáo hạn / Tất toán — {0}", holding.AccountName),
            Content = DialogService.WrapInAdaptiveScroll(panel, XamlRoot),
            PrimaryButtonText = _loc.GetString("Savings.Settle.ConfirmBtn", "Xác nhận"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg, DialogSize.Medium);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            var mode = modeCombo.SelectedIndex switch
            {
                1 => SavingsSettlementMode.RolloverPrincipalOnly,
                2 => SavingsSettlementMode.RolloverPrincipalAndInterest,
                3 => SavingsSettlementMode.EarlySettle,
                _ => SavingsSettlementMode.Withdraw
            };
            var payoutId = (payoutCombo.SelectedItem as AccountSummary)?.Account.Id;
            if (mode != SavingsSettlementMode.RolloverPrincipalAndInterest && string.IsNullOrWhiteSpace(payoutId))
            {
                return;
            }
            interestInput.TryParseMinor(out var actualInterest);
            var settleDate = datePicker.IsoDate;

            await ViewModel.SettleSavingsAsync(new SettleSavingsRequest(
                vaultId,
                holding.AccountId,
                settleDate,
                mode,
                Math.Max(0L, actualInterest),
                payoutId,
                string.IsNullOrWhiteSpace(notesBox.Text) ? null : notesBox.Text.Trim()));
        }
    }
}
