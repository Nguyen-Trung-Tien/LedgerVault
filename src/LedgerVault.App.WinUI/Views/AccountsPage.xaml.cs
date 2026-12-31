using System.Globalization;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class AccountsPage : Page, IPageShortcutTarget
{
    public AccountsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ToastNotificationService _toast;
    private readonly ICorrelationContext _correlationContext;
    private bool _openCreateAfterLoad;

    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();

    public AccountsPage()
    {
        NavigationCacheMode = NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<AccountsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _toast = App.Services.GetRequiredService<ToastNotificationService>();
        _correlationContext = App.Services.GetRequiredService<ICorrelationContext>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        ViewModel.ErrorOccurred -= OnViewModelErrorOccurred;
        ViewModel.ErrorOccurred += OnViewModelErrorOccurred;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ApplyLocalizedText();
        await ViewModel.LoadAsync();
        if (_openCreateAfterLoad)
        {
            _openCreateAfterLoad = false;
            await ShowCreateAccountDialogAsync();
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (string.Equals(e.Parameter as string, "create", StringComparison.OrdinalIgnoreCase))
        {
            _openCreateAfterLoad = true;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
        ViewModel.ErrorOccurred -= OnViewModelErrorOccurred;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AccountsViewModel.HasStatusNotice) && ViewModel.HasStatusNotice && !string.IsNullOrWhiteSpace(ViewModel.StatusNoticeText))
        {
            _toast.ShowSuccess(ViewModel.StatusNoticeText);
            ViewModel.HasStatusNotice = false;
        }
        else if (e.PropertyName == nameof(AccountsViewModel.HasError) && ViewModel.HasError && !string.IsNullOrWhiteSpace(ViewModel.ErrorMessage))
        {
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ViewModel.ErrorMessage);
        }
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalizedText);
    }

    private void OnViewModelErrorOccurred(object? sender, AppError error)
    {
        DispatcherQueue.TryEnqueue(() =>
            ErrorStateView.SetError(error, _correlationContext.CorrelationId));
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Accounts.Title", "Accounts & Wallets");
        PageShell.Subtitle = _loc.GetString("Accounts.Subtitle", "Manage cash, bank accounts, savings, cards, and opening balances.");
        AddAccountText.Text = _loc.GetString("Accounts.AddButton", "Add Wallet");
        BatchAddText.Text = _loc.GetString("Accounts.BatchAddButton", "Thêm nhiều ví");
        RefreshText.Text = _loc.GetString("Accounts.Refresh", "Refresh");
        StarterBundleText.Text = _loc.GetString("Accounts.CreateStarterBundle", "Tạo nhanh bộ ví mẫu");
        TotalAssetsCard.Label = _loc.GetString("Accounts.TotalAssets", "TỔNG TÀI SẢN");
        TotalLiabilitiesCard.Label = _loc.GetString("Accounts.TotalLiabilities", "TỔNG NỢ PHẢI TRẢ");
        CountCard.Label = _loc.GetString("Accounts.CountLabel", "SỐ TÀI KHOẢN");
        var archivedLabel = _loc.GetString("Accounts.ShowArchived", "Show archived");
        ShowArchivedToggle.OffContent = archivedLabel;
        ShowArchivedToggle.OnContent = archivedLabel;
        EmptyStateView.Title = _loc.GetString("Accounts.EmptyTitle", "No accounts or wallets yet");
        EmptyStateView.Description = _loc.GetString("Accounts.Empty", "Create your first cash wallet, bank account, credit card, or savings account to start tracking real balances.");
        EmptyStateView.ActionText = _loc.GetString("Accounts.AddButton", "Add Wallet");
    }

    private async void OnCreateAccountShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowCreateAccountDialogAsync();
    }

    private async void OnRefreshShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ViewModel.LoadAsync();
    }

    private async void OnCreateAccountClick(object sender, RoutedEventArgs e)
    {
        await ShowCreateAccountDialogAsync();
    }

    private async void OnCreateStarterBundleClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.CreateAccountAsync(ResolveUniqueWalletName("Tiền mặt"), AccountType.Asset, AccountSubType.Cash, "VND", isLiquid: true, openingBalanceMinor: 0);
        await ViewModel.CreateAccountAsync(ResolveUniqueWalletName("Ngân hàng chính"), AccountType.Asset, AccountSubType.Bank, "VND", isLiquid: true, openingBalanceMinor: 0);
        await ViewModel.CreateAccountAsync(ResolveUniqueWalletName("Quỹ tiết kiệm"), AccountType.Asset, AccountSubType.Savings, "VND", isLiquid: false, openingBalanceMinor: 0);
    }

    private string ResolveUniqueWalletName(string baseName)
    {
        var existing = ViewModel.Accounts
            .Select(a => a.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!existing.Contains(baseName))
        {
            return baseName;
        }

        for (var i = 2; i <= 99; i++)
        {
            var candidate = $"{baseName} {i}";
            if (!existing.Contains(candidate))
            {
                return candidate;
            }
        }

        return $"{baseName} {DateTime.Now:HHmm}";
    }

    private async void OnBatchAddWalletsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Controls.Shared.BatchCreateWalletsDialog { XamlRoot = XamlRoot };
        await dlg.ShowAsync();
        if (dlg.CreatedCount > 0)
        {
            await ViewModel.LoadAsync();
        }
    }

    private async Task ShowCreateAccountDialogAsync()
    {
        var typeOptions = new List<AccountOption<AccountType>>
        {
            new(AccountType.Asset, ViewModel.GetTypeLabel(AccountType.Asset)),
            new(AccountType.Liability, ViewModel.GetTypeLabel(AccountType.Liability))
        };

        var subTypeOptions = new List<AccountOption<AccountSubType>>
        {
            new(AccountSubType.Cash, ViewModel.GetSubTypeLabel(AccountSubType.Cash)),
            new(AccountSubType.Bank, ViewModel.GetSubTypeLabel(AccountSubType.Bank)),
            new(AccountSubType.CreditCard, ViewModel.GetSubTypeLabel(AccountSubType.CreditCard)),
            new(AccountSubType.Savings, ViewModel.GetSubTypeLabel(AccountSubType.Savings)),
            new(AccountSubType.Investment, ViewModel.GetSubTypeLabel(AccountSubType.Investment)),
            new(AccountSubType.Gold, ViewModel.GetSubTypeLabel(AccountSubType.Gold)),
            new(AccountSubType.Loan, ViewModel.GetSubTypeLabel(AccountSubType.Loan))
        };

        var nameBox = new TextBox
        {
            Header = _loc.GetString("Accounts.NameHeader", "Account / Wallet Name"),
            PlaceholderText = _loc.GetString("Accounts.NamePlaceholder", "Cash Wallet, Vietcombank, Visa...")
        };
        ApplyStyleIfExists(nameBox, "LedgerTextBoxStyle");

        var subTypeCombo = new ComboBox
        {
            Header = _loc.GetString("Accounts.SubTypeHeader", "Sub-Type"),
            ItemsSource = subTypeOptions,
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ApplyStyleIfExists(subTypeCombo, "LedgerComboBoxStyle");

        var typeCombo = new ComboBox
        {
            Header = _loc.GetString("Accounts.TypeHeader", "Account Type"),
            ItemsSource = typeOptions,
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ApplyStyleIfExists(typeCombo, "LedgerComboBoxStyle");

        var defaultCurrency = string.Equals(ViewModel.BaseCurrency, "USD", StringComparison.OrdinalIgnoreCase) ? "USD" : "VND";
        var currencyCombo = new ComboBox
        {
            Header = _loc.GetString("Accounts.CurrencyHeader", "Currency"),
            ItemsSource = new[] { "VND", "USD" },
            SelectedIndex = defaultCurrency == "USD" ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ApplyStyleIfExists(currencyCombo, "LedgerComboBoxStyle");

        var openingInput = new Controls.UI.CurrencyInput
        {
            Header = _loc.GetString("Accounts.OpeningBalanceHeaderVnd", "Số dư đầu kỳ"),
            CurrencyCode = defaultCurrency
        };

        var liquidCheck = new CheckBox
        {
            Content = _loc.GetString("Accounts.IsLiquid", "Thanh khoản (dùng chi tiêu ngay)"),
            IsChecked = true
        };

        var addAnotherCheck = new CheckBox
        {
            Content = _loc.GetString("Accounts.SaveAndAddAnother", "Lưu & thêm ví tiếp"),
            IsChecked = false
        };

        // Optional Credit Card / Loan profile fields shown automatically when SubType is CreditCard or Loan
        var creditLimitInput = new Controls.UI.CurrencyInput
        {
            Header = _loc.GetString("Debts.Dialog.CreditLimit", "Hạn mức tín dụng"),
            CurrencyCode = "VND"
        };
        var aprBox = new Controls.UI.SmartNumberInput
        {
            Header = _loc.GetString("Debts.Dialog.Apr", "Lãi suất năm (%)"),
            Minimum = 0,
            Maximum = 100,
            Step = 0.5m,
            DefaultValue = 24,
            Value = 24,
            Suffix = "%"
        };
        aprBox.SetPresets(12, 18, 24, 30);
        var minPayInput = new Controls.UI.CurrencyInput
        {
            Header = _loc.GetString("Debts.Dialog.MinPayment", "Thanh toán tối thiểu / tháng"),
            CurrencyCode = "VND"
        };
        var stmtDayBox = new Controls.UI.SmartNumberInput
        {
            Header = _loc.GetString("Debts.Dialog.StatementDay", "Ngày chốt sao kê (1-28)"),
            Minimum = 1,
            Maximum = 31,
            DefaultValue = 20,
            IsInteger = true,
            Value = 20
        };
        var dueDayBox = new Controls.UI.SmartNumberInput
        {
            Header = _loc.GetString("Debts.Dialog.DueDay", "Ngày đến hạn thanh toán (1-28)"),
            Minimum = 1,
            Maximum = 31,
            DefaultValue = 5,
            IsInteger = true,
            Value = 5
        };
        var totalInstBox = new Controls.UI.SmartNumberInput
        {
            Header = _loc.GetString("Debts.Dialog.TotalInstallments", "Tổng số kỳ trả góp (0 = không)"),
            Minimum = 0,
            Maximum = 360,
            DefaultValue = 0,
            IsInteger = true,
            Value = 0,
            Suffix = "kỳ"
        };
        totalInstBox.SetPresets(0, 6, 12, 24);
        var debtSectionHeader = new TextBlock
        {
            Text = _loc.GetString("Debts.Configure", "Cấu hình Thẻ & Khoản nợ"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 12.5
        };
        var debtProfilePanel = new StackPanel
        {
            Spacing = 8,
            Visibility = Visibility.Collapsed
        };
        debtProfilePanel.Children.Add(debtSectionHeader);
        debtProfilePanel.Children.Add(DialogService.CreateTwoColumnRow(creditLimitInput, minPayInput));
        debtProfilePanel.Children.Add(DialogService.CreateTwoColumnRow(aprBox, totalInstBox));
        debtProfilePanel.Children.Add(DialogService.CreateTwoColumnRow(stmtDayBox, dueDayBox));

        // Optional Savings deposit profile fields shown automatically when SubType is Savings
        var savRateBox = new Controls.UI.SmartNumberInput
        {
            Header = _loc.GetString("Savings.Dialog.AnnualRate", "Lãi suất năm (%/năm)"),
            Minimum = 0,
            Maximum = 100,
            Step = 0.1m,
            DefaultValue = 6,
            Value = 6,
            Suffix = "%"
        };
        savRateBox.SetPresets(4.5m, 5.5m, 6m, 7m);
        var savTermBox = new Controls.UI.SmartNumberInput
        {
            Header = _loc.GetString("Savings.Dialog.TermMonths", "Kỳ hạn (tháng, 0 = không kỳ hạn)"),
            Minimum = 0,
            Maximum = 120,
            DefaultValue = 6,
            IsInteger = true,
            Value = 6,
            Suffix = "T"
        };
        savTermBox.SetPresets(1, 3, 6, 12, 24);
        var savStartPicker = new Controls.UI.SmartDateInput
        {
            Header = _loc.GetString("Savings.Dialog.StartDate", "Ngày gửi"),
            Date = DateOnly.FromDateTime(DateTime.Now)
        };
        var savRolloverCombo = new ComboBox
        {
            Header = _loc.GetString("Savings.Dialog.RolloverMode", "Hình thức tái tục"),
            ItemsSource = new[]
            {
                _loc.GetString("Savings.Rollover.None", "Không tái tục (rút gốc + lãi)"),
                _loc.GetString("Savings.Rollover.PrincipalOnly", "Tái tục gốc (rút lãi)"),
                _loc.GetString("Savings.Rollover.PrincipalAndInterest", "Tái tục gốc + lãi")
            },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var savEarlyRateBox = new Controls.UI.SmartNumberInput
        {
            Header = _loc.GetString("Savings.Dialog.EarlyRate", "Lãi suất rút trước hạn (%/năm)"),
            Minimum = 0,
            Maximum = 100,
            Step = 0.1m,
            DefaultValue = 0.1m,
            Value = 0.1m,
            Suffix = "%"
        };
        var savSectionHeader = new TextBlock
        {
            Text = _loc.GetString("Savings.Configure", "Cấu hình Sổ tiết kiệm"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 12.5
        };
        var savingsProfilePanel = new StackPanel
        {
            Spacing = 8,
            Visibility = Visibility.Collapsed
        };
        savingsProfilePanel.Children.Add(savSectionHeader);
        savingsProfilePanel.Children.Add(DialogService.CreateTwoColumnRow(savRateBox, savEarlyRateBox));
        savingsProfilePanel.Children.Add(DialogService.CreateTwoColumnRow(savTermBox, savStartPicker));
        savingsProfilePanel.Children.Add(savRolloverCombo);

        var inlineError = new Controls.Shared.NoticeStrip
        {
            Severity = Controls.Shared.NoticeSeverity.Error,
            IsClosable = false,
            IsOpen = false
        };

        var inlineSuccess = new Controls.Shared.NoticeStrip
        {
            Severity = Controls.Shared.NoticeSeverity.Success,
            IsClosable = true,
            IsOpen = false
        };

        var presetLabel = new TextBlock
        {
            Text = _loc.GetString("Accounts.QuickPresets", "Gợi ý nhanh:"),
            FontSize = 11.5
        };
        if (ThemeService.ResolveBrush("Brush.Text.Secondary", ActualTheme) is Microsoft.UI.Xaml.Media.Brush secBrush)
        {
            presetLabel.Foreground = secBrush;
        }
        var presetPanel = new Controls.Layout.ResponsiveWrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };
        (string Label, AccountSubType SubType, bool IsLiquid)[] presets =
        [
            ("Tiền mặt", AccountSubType.Cash, true),
            ("Vietcombank", AccountSubType.Bank, true),
            ("Techcombank", AccountSubType.Bank, true),
            ("MB Bank", AccountSubType.Bank, true),
            ("BIDV", AccountSubType.Bank, true),
            ("VietinBank", AccountSubType.Bank, true),
            ("Agribank", AccountSubType.Bank, true),
            ("ACB", AccountSubType.Bank, true),
            ("VPBank", AccountSubType.Bank, true),
            ("TPBank", AccountSubType.Bank, true),
            ("Sacombank", AccountSubType.Bank, true),
            ("MoMo", AccountSubType.Cash, true),
            ("ZaloPay", AccountSubType.Cash, true),
            ("VNPay", AccountSubType.Cash, true),
            ("ShopeePay", AccountSubType.Cash, true),
            ("Thẻ tín dụng", AccountSubType.CreditCard, false),
            ("Sổ tiết kiệm", AccountSubType.Savings, false),
            ("Vàng / SJC", AccountSubType.Gold, false),
            ("Chứng khoán", AccountSubType.Investment, false),
            ("Khoản vay", AccountSubType.Loan, false)
        ];
        foreach (var p in presets)
        {
            var btn = new Button { Content = p.Label, MinHeight = 26, Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5 };
            ApplyStyleIfExists(btn, "LedgerButtonStyle");
            var preset = p;
            btn.Click += (_, _) =>
            {
                nameBox.Text = ResolveUniqueWalletName(preset.Label);
                var idx = subTypeOptions.FindIndex(o => o.Value == preset.SubType);
                if (idx >= 0) subTypeCombo.SelectedIndex = idx;
                liquidCheck.IsChecked = preset.IsLiquid;
            };
            presetPanel.Children.Add(btn);
        }

        subTypeCombo.SelectionChanged += (_, _) =>
        {
            if (subTypeCombo.SelectedItem is AccountOption<AccountSubType> opt)
            {
                var isLiability = opt.Value is AccountSubType.CreditCard or AccountSubType.Loan;
                typeCombo.SelectedIndex = isLiability ? 1 : 0;
                liquidCheck.IsChecked = opt.Value is AccountSubType.Cash or AccountSubType.Bank;
                debtProfilePanel.Visibility = isLiability ? Visibility.Visible : Visibility.Collapsed;
                savingsProfilePanel.Visibility = opt.Value == AccountSubType.Savings ? Visibility.Visible : Visibility.Collapsed;
            }
        };

        currencyCombo.SelectionChanged += (_, _) =>
        {
            var cur = currencyCombo.SelectedItem as string ?? "VND";
            openingInput.CurrencyCode = cur;
            creditLimitInput.CurrencyCode = cur;
            minPayInput.CurrencyCode = cur;
        };

        var checkRow = new Controls.Layout.ResponsiveWrapPanel { HorizontalSpacing = 16, VerticalSpacing = 2 };
        liquidCheck.MinWidth = 0;
        addAnotherCheck.MinWidth = 0;
        checkRow.Children.Add(liquidCheck);
        checkRow.Children.Add(addAnotherCheck);

        var panel = new StackPanel { Spacing = 8, MinWidth = 560, MaxWidth = 620 };
        panel.Children.Add(inlineError);
        panel.Children.Add(inlineSuccess);
        panel.Children.Add(presetLabel);
        panel.Children.Add(presetPanel);
        panel.Children.Add(DialogService.CreateTwoColumnRow(nameBox, subTypeCombo));
        panel.Children.Add(DialogService.CreateTwoColumnRow(typeCombo, currencyCombo));
        panel.Children.Add(openingInput);
        panel.Children.Add(debtProfilePanel);
        panel.Children.Add(savingsProfilePanel);
        panel.Children.Add(checkRow);

        var dialogScroll = DialogService.WrapInAdaptiveScroll(panel, XamlRoot);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Accounts.CreateTitle", "Add New Wallet / Account"),
            Content = dialogScroll,
            PrimaryButtonText = _loc.GetString("Accounts.SaveButton", "Save Account"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog, DialogSize.Medium);

        nameBox.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            inlineError.IsOpen = false;
            var trimmedName = nameBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(trimmedName))
            {
                args.Cancel = true;
                inlineError.Message = _loc.GetString("Accounts.ValidationNameRequired", "Please enter an account or wallet name.");
                inlineError.IsOpen = true;
                return;
            }

            var currency = currencyCombo.SelectedItem as string ?? "VND";
            long openingMinor = 0;
            if (!string.IsNullOrWhiteSpace(openingInput.Text) && !openingInput.TryParseMinor(out openingMinor))
            {
                args.Cancel = true;
                inlineError.Message = _loc.GetString("Accounts.ValidationOpeningInvalid", "Invalid opening balance.");
                inlineError.IsOpen = true;
                return;
            }

            var type = typeCombo.SelectedItem is AccountOption<AccountType> t ? t.Value : AccountType.Asset;
            var subType = subTypeCombo.SelectedItem is AccountOption<AccountSubType> s ? s.Value : AccountSubType.Cash;
            var deferral = args.GetDeferral();
            try
            {
                var result = await ViewModel.CreateAccountAsync(
                    trimmedName,
                    type,
                    subType,
                    currency,
                    liquidCheck.IsChecked ?? false,
                    openingMinor);

                if (!result.IsSuccess && result.Error is { } err)
                {
                    args.Cancel = true;
                    inlineError.Message = _loc.GetErrorMessage(err);
                    inlineError.IsOpen = true;
                    return;
                }

                // Persist debt/credit card profile immediately when created as CreditCard or Loan
                if (result.IsSuccess && result.Value is not null && debtProfilePanel.Visibility == Visibility.Visible)
                {
                    var debtSvc = App.Services.GetRequiredService<IDebtService>();
                    var vaultSvc = App.Services.GetRequiredService<IVaultService>();
                    var vaultId = string.IsNullOrWhiteSpace(vaultSvc.ActiveVaultId) ? "default" : vaultSvc.ActiveVaultId;
                    creditLimitInput.TryParseMinor(out var limitMinor);
                    minPayInput.TryParseMinor(out var minPayMinor);
                    var apr = aprBox.Value;
                    var stmtDay = Math.Clamp(stmtDayBox.IntValue, 1, 31);
                    var dueDay = Math.Clamp(dueDayBox.IntValue, 1, 31);
                    var totalInst = Math.Max(0, totalInstBox.IntValue);

                    var debtRes = await debtSvc.UpsertDebtProfileAsync(new UpsertDebtProfileRequest(
                        vaultId,
                        result.Value.Account.Id,
                        Math.Max(0L, limitMinor),
                        stmtDay,
                        dueDay,
                        apr,
                        Math.Max(0L, minPayMinor),
                        totalInst,
                        0));
                    if (!debtRes.IsSuccess && debtRes.Error is { } debtErr)
                    {
                        args.Cancel = true;
                        inlineError.Message = _loc.GetErrorMessage(debtErr);
                        inlineError.IsOpen = true;
                        return;
                    }
                }

                // Persist savings profile immediately when created as Savings account
                if (result.IsSuccess && result.Value is not null && savingsProfilePanel.Visibility == Visibility.Visible)
                {
                    var assetSvc = App.Services.GetRequiredService<IAssetService>();
                    var vaultSvc = App.Services.GetRequiredService<IVaultService>();
                    var vaultId = string.IsNullOrWhiteSpace(vaultSvc.ActiveVaultId) ? "default" : vaultSvc.ActiveVaultId;
                    var annualRate = savRateBox.Value;
                    var earlyRate = savEarlyRateBox.Value;
                    var termMonths = Math.Max(0, savTermBox.IntValue);
                    var startDate = savStartPicker.IsoDate;
                    var rollover = savRolloverCombo.SelectedIndex switch
                    {
                        1 => SavingsRolloverMode.PrincipalOnly,
                        2 => SavingsRolloverMode.PrincipalAndInterest,
                        _ => SavingsRolloverMode.None
                    };
                    var savRes = await assetSvc.UpsertSavingsProfileAsync(new UpsertSavingsProfileRequest(
                        vaultId,
                        result.Value.Account.Id,
                        Math.Max(0L, openingMinor),
                        annualRate,
                        earlyRate,
                        termMonths,
                        startDate,
                        rollover));
                    if (!savRes.IsSuccess && savRes.Error is { } savErr)
                    {
                        args.Cancel = true;
                        inlineError.Message = _loc.GetErrorMessage(savErr);
                        inlineError.IsOpen = true;
                        return;
                    }
                }

                if (addAnotherCheck.IsChecked == true)
                {
                    args.Cancel = true;
                    inlineSuccess.Message = _loc.Format("Accounts.AddedContinueNotice", "Đã thêm \"{0}\" — tiếp tục thêm ví tiếp theo.", trimmedName);
                    inlineSuccess.IsOpen = true;
                    nameBox.Text = string.Empty;
                    openingInput.Text = string.Empty;
                    creditLimitInput.Text = string.Empty;
                    minPayInput.Text = string.Empty;
                    inlineError.IsOpen = false;
                    nameBox.Focus(FocusState.Programmatic);
                }
            }
            finally
            {
                deferral.Complete();
            }
        };

        await dialog.ShowAsync();
    }

    private async void OnEditAccountClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AccountListItem item })
        {
            return;
        }

        var subTypeOptions = new List<AccountOption<AccountSubType>>
        {
            new(AccountSubType.Cash, ViewModel.GetSubTypeLabel(AccountSubType.Cash)),
            new(AccountSubType.Bank, ViewModel.GetSubTypeLabel(AccountSubType.Bank)),
            new(AccountSubType.CreditCard, ViewModel.GetSubTypeLabel(AccountSubType.CreditCard)),
            new(AccountSubType.Savings, ViewModel.GetSubTypeLabel(AccountSubType.Savings)),
            new(AccountSubType.Investment, ViewModel.GetSubTypeLabel(AccountSubType.Investment)),
            new(AccountSubType.Gold, ViewModel.GetSubTypeLabel(AccountSubType.Gold)),
            new(AccountSubType.Loan, ViewModel.GetSubTypeLabel(AccountSubType.Loan))
        };

        var nameBox = new TextBox
        {
            Header = _loc.GetString("Accounts.NameHeader", "Account / Wallet Name"),
            Text = item.Name
        };
        ApplyStyleIfExists(nameBox, "LedgerTextBoxStyle");

        var subTypeCombo = new ComboBox
        {
            Header = _loc.GetString("Accounts.SubTypeHeader", "Sub-Type"),
            ItemsSource = subTypeOptions,
            SelectedItem = subTypeOptions.FirstOrDefault(o => o.Value == item.SubType) ?? subTypeOptions[0],
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ApplyStyleIfExists(subTypeCombo, "LedgerComboBoxStyle");

        var liquidCheck = new CheckBox
        {
            Content = _loc.GetString("Accounts.IsLiquid", "Liquid (immediately spendable)"),
            IsChecked = item.IsLiquid
        };

        var inlineError = new Controls.Shared.NoticeStrip
        {
            Severity = Controls.Shared.NoticeSeverity.Error,
            IsClosable = false,
            IsOpen = false
        };

        var inlineSuccess = new Controls.Shared.NoticeStrip
        {
            Severity = Controls.Shared.NoticeSeverity.Success,
            IsClosable = true,
            IsOpen = false
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(inlineError);
        panel.Children.Add(nameBox);
        panel.Children.Add(subTypeCombo);
        panel.Children.Add(liquidCheck);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Accounts.EditTitle", "Edit Account"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Accounts.SaveButton", "Save Account"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            inlineError.IsOpen = false;
            var trimmedName = nameBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(trimmedName))
            {
                args.Cancel = true;
                inlineError.Message = _loc.GetString("Accounts.ValidationNameRequired", "Please enter an account or wallet name.");
                inlineError.IsOpen = true;
                return;
            }

            var subType = subTypeCombo.SelectedItem is AccountOption<AccountSubType> s ? s.Value : item.SubType;
            var deferral = args.GetDeferral();
            try
            {
                var result = await ViewModel.UpdateAccountAsync(
                    item,
                    trimmedName,
                    subType,
                    liquidCheck.IsChecked ?? false);

                if (!result.IsSuccess && result.Error is { } err)
                {
                    args.Cancel = true;
                    inlineError.Message = _loc.GetErrorMessage(err);
                    inlineError.IsOpen = true;
                }
            }
            finally
            {
                deferral.Complete();
            }
        };

        await dialog.ShowAsync();
    }

    private async void OnToggleArchiveClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AccountListItem item })
        {
            return;
        }

        var isArchiving = !item.IsArchived;
        var title = isArchiving
            ? _loc.GetString("Accounts.ArchiveConfirmTitle", "Archive this account?")
            : _loc.GetString("Accounts.RestoreConfirmTitle", "Restore this account?");
        var messageFormat = isArchiving
            ? _loc.GetString("Accounts.ArchiveConfirmMessage", "Account \"{0}\" will be hidden from the active list while keeping its ledger history intact.")
            : _loc.GetString("Accounts.RestoreConfirmMessage", "Restore account \"{0}\" to the active list?");
        var confirmText = isArchiving
            ? _loc.GetString("Accounts.Archive", "Archive")
            : _loc.GetString("Accounts.Unarchive", "Restore");

        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            title,
            string.Format(CultureInfo.CurrentCulture, messageFormat, item.Name),
            isArchiving ? DialogVariant.Danger : DialogVariant.Standard,
            confirmText);

        if (!confirmed)
        {
            return;
        }

        await ViewModel.ToggleArchiveAsync(item);
    }

    private async void OnDeleteAccountClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AccountListItem item })
        {
            return;
        }

        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Accounts.DeleteConfirmTitle", "Xóa vĩnh viễn tài khoản?"),
            string.Format(
                CultureInfo.CurrentCulture,
                _loc.GetString("Accounts.DeleteConfirmMessage", "Xóa tài khoản \"{0}\"? Chỉ xóa được tài khoản chưa có giao dịch phát sinh (nếu đã có, hãy dùng Lưu trữ)."),
                item.Name),
            DialogVariant.Danger,
            _loc.GetString("Common.Delete", "Xóa"));

        if (!confirmed)
        {
            return;
        }

        var errKey = await ViewModel.DeleteAccountAsync(item);
        if (string.Equals(errKey, ErrorCodes.LedgerAccountHasEntries, StringComparison.Ordinal)
            || string.Equals(errKey, "Accounts.Error.InUse", StringComparison.Ordinal))
        {
            await ShowAccountInUseDialogAsync(item);
        }
    }

    private async Task ShowAccountInUseDialogAsync(AccountListItem item)
    {
        var hintText = new TextBlock
        {
            Text = _loc.GetString("Accounts.ForceDeleteHint", "Khuyến nghị chọn \"Lưu trữ\" để giữ nguyên toàn bộ lịch sử đối soát."),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        };
        if (ThemeService.ResolveBrush("Brush.Text.Secondary", ActualTheme) is Microsoft.UI.Xaml.Media.Brush secBrush)
        {
            hintText.Foreground = secBrush;
        }

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Accounts.InUseTitle", "Tài khoản đã có phát sinh"),
            Content = hintText,
            PrimaryButtonText = _loc.GetString("Accounts.Archive", "Lưu trữ"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        var result = await dlg.ShowAsync();
        if (result == ContentDialogResult.Primary && !item.IsArchived)
        {
            await ViewModel.ToggleArchiveAsync(item);
        }
    }

    private static void ApplyStyleIfExists(FrameworkElement element, string styleKey)
    {
        if (global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(styleKey, out var obj)
            && obj is Style style)
        {
            element.Style = style;
        }
    }
}
