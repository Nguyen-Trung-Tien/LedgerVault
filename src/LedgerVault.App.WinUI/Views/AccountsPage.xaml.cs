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

public sealed partial class AccountsPage : Page
{
    public AccountsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ToastNotificationService _toast;
    private readonly ICorrelationContext _correlationContext;

    public AccountsPage()
    {
        ViewModel = App.Services.GetRequiredService<AccountsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _toast = App.Services.GetRequiredService<ToastNotificationService>();
        _correlationContext = App.Services.GetRequiredService<ICorrelationContext>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loc.LanguageChanged += OnLanguageChanged;
        ViewModel.ErrorOccurred += OnViewModelErrorOccurred;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizedText();
        await ViewModel.LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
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

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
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
        await ViewModel.CreateAccountAsync("Tiền mặt", AccountType.Asset, AccountSubType.Cash, "VND", isLiquid: true, openingBalanceMinor: 0);
        await ViewModel.CreateAccountAsync("Ngân hàng chính", AccountType.Asset, AccountSubType.Bank, "VND", isLiquid: true, openingBalanceMinor: 0);
        await ViewModel.CreateAccountAsync("Quỹ tiết kiệm", AccountType.Asset, AccountSubType.Savings, "VND", isLiquid: false, openingBalanceMinor: 0);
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

        var currencyCombo = new ComboBox
        {
            Header = _loc.GetString("Accounts.CurrencyHeader", "Currency"),
            ItemsSource = new[] { "VND", "USD" },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ApplyStyleIfExists(currencyCombo, "LedgerComboBoxStyle");

        var openingInput = new Controls.UI.CurrencyInput
        {
            Header = _loc.GetString("Accounts.OpeningBalanceHeaderVnd", "Số dư đầu kỳ"),
            CurrencyCode = "VND"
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

        var inlineError = new InfoBar
        {
            Severity = InfoBarSeverity.Error,
            IsClosable = false,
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
                nameBox.Text = preset.Label;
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
            }
        };

        currencyCombo.SelectionChanged += (_, _) =>
        {
            openingInput.CurrencyCode = currencyCombo.SelectedItem as string ?? "VND";
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 400 };
        panel.Children.Add(inlineError);
        panel.Children.Add(presetLabel);
        panel.Children.Add(presetPanel);
        panel.Children.Add(nameBox);
        panel.Children.Add(subTypeCombo);
        panel.Children.Add(typeCombo);
        panel.Children.Add(currencyCombo);
        panel.Children.Add(openingInput);
        panel.Children.Add(liquidCheck);
        panel.Children.Add(addAnotherCheck);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Accounts.CreateTitle", "Add New Wallet / Account"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Accounts.SaveButton", "Save Account"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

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

                if (addAnotherCheck.IsChecked == true)
                {
                    args.Cancel = true;
                    nameBox.Text = string.Empty;
                    openingInput.Text = string.Empty;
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

        var inlineError = new InfoBar
        {
            Severity = InfoBarSeverity.Error,
            IsClosable = false,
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
        if (string.Equals(errKey, "Accounts.Error.InUse", StringComparison.Ordinal))
        {
            await ShowAccountInUseDialogAsync(item);
        }
    }

    private async Task ShowAccountInUseDialogAsync(AccountListItem item)
    {
        var confirmBox = new TextBox
        {
            Header = string.Format(
                CultureInfo.CurrentCulture,
                _loc.GetString("Accounts.ForceDeletePrompt", "Tài khoản đang có giao dịch. Gõ đúng tên \"{0}\" để xóa vĩnh viễn kèm giao dịch:"),
                item.Name),
            PlaceholderText = item.Name
        };
        ApplyStyleIfExists(confirmBox, "LedgerTextBoxStyle");

        var hintText = new TextBlock
        {
            Text = _loc.GetString("Accounts.ForceDeleteHint", "Khuyến nghị chọn \"Lưu trữ\" để giữ nguyên toàn bộ lịch sử đối soát."),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        if (ThemeService.ResolveBrush("Brush.Text.Secondary", ActualTheme) is Microsoft.UI.Xaml.Media.Brush secBrush)
        {
            hintText.Foreground = secBrush;
        }

        var panel = new StackPanel { Spacing = 10, MinWidth = 360 };
        panel.Children.Add(hintText);
        panel.Children.Add(confirmBox);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Accounts.InUseTitle", "Tài khoản đã có phát sinh"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Accounts.Archive", "Lưu trữ"),
            SecondaryButtonText = _loc.GetString("Accounts.ForceDeleteBtn", "Xóa vĩnh viễn"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsSecondaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        confirmBox.TextChanged += (_, _) =>
        {
            dlg.IsSecondaryButtonEnabled = string.Equals(confirmBox.Text?.Trim(), item.Name, StringComparison.Ordinal);
        };

        var result = await dlg.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            if (!item.IsArchived)
            {
                await ViewModel.ToggleArchiveAsync(item);
            }
        }
        else if (result == ContentDialogResult.Secondary)
        {
            await ViewModel.ForceDeleteAccountAsync(item);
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
