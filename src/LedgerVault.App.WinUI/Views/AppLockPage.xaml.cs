using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class AppLockPage : Page
{
    public AppLockViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly IAppLockService _appLockService;
    private readonly IVaultCryptoService _vaultCrypto;
    private readonly IAccountService _accountService;

    public AppLockPage()
    {
        ViewModel = App.Services.GetRequiredService<AppLockViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _appLockService = App.Services.GetRequiredService<IAppLockService>();
        _vaultCrypto = App.Services.GetRequiredService<IVaultCryptoService>();
        _accountService = App.Services.GetRequiredService<IAccountService>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ViewModel.VaultUnlocked += OnVaultUnlocked;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Vaults.CollectionChanged += OnVaultsCollectionChanged;
    }

    private void OnVaultsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(UpdateActionButtonsState);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppLockViewModel.HasPinConfigured)
            or nameof(AppLockViewModel.IsLockedOut)
            or nameof(AppLockViewModel.SelectedVault))
        {
            DispatcherQueue.TryEnqueue(UpdateActionButtonsState);
        }
    }

    private void UpdateActionButtonsState()
    {
        var hasPin = ViewModel.HasPinConfigured;
        PinSectionPanel.Visibility = hasPin ? Visibility.Visible : Visibility.Collapsed;
        RecoveryExpander.Visibility = hasPin ? Visibility.Visible : Visibility.Collapsed;
        ForgotPinButton.Visibility = hasPin ? Visibility.Visible : Visibility.Collapsed;
        HelloButton.Visibility = hasPin ? Visibility.Visible : Visibility.Collapsed;

        UnlockButton.Text = hasPin
            ? _loc.GetString("Lock.UnlockButton", "Mở khóa")
            : _loc.GetString("Lock.OpenVaultButton", "Vào két");
        PinBox.IsEnabled = hasPin && !ViewModel.IsLockedOut;
        UnlockButton.IsEnabled = !hasPin || (!ViewModel.IsLockedOut && (PinBox.Password?.Length ?? 0) == 6);
        RecoveryUnlockButton.IsEnabled = hasPin && !string.IsNullOrWhiteSpace(RecoveryKeyBox.Text);
        DeleteVaultButton.IsEnabled = ViewModel.Vaults.Count > 1 && ViewModel.SelectedVault is not null;
    }

    private void OnRecoveryKeyTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateActionButtonsState();
    }

    private void OnVaultUnlocked(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (MainWindow.CurrentInstance is { } main)
            {
                main.NavigateToTag("dashboard");
            }
            else
            {
                Frame?.Navigate(typeof(DashboardPage));
            }
        });
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizedText();
        await ViewModel.LoadAsync();
        UpdateActionButtonsState();
        if (ViewModel.HasPinConfigured && !ViewModel.IsLockedOut)
        {
            PinBox.Focus(FocusState.Programmatic);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.VaultUnlocked -= OnVaultUnlocked;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Vaults.CollectionChanged -= OnVaultsCollectionChanged;
        ViewModel.Dispose();
    }

    private void ApplyLocalizedText()
    {
        TitleText.Text = _loc.GetString("Lock.Title", "Unlock Vault");
        SubtitleText.Text = _loc.GetString("Lock.Subtitle", "Local-first AES-256 encrypted workspace.");
        VaultLabel.Text = _loc.GetString("Lock.ActiveVault", "ACTIVE VAULT");
        PinLabel.Text = _loc.GetString("Lock.PinLabel", "6-DIGIT PIN");
        var showTip = _loc.GetString("Common.ShowPassword", "Hiện mật khẩu");
        ToolTipService.SetToolTip(PinRevealButton, showTip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PinRevealButton, showTip);
        ForgotPinButton.Content = _loc.GetString("Lock.ForgotPin", "Quên mã PIN?");
        UpdateActionButtonsState();
        HelloLabel.Text = _loc.GetString("Lock.WindowsHello", "Windows Hello");
        SetPinLabel.Text = _loc.GetString("Lock.SetPin", "Set / Change PIN");
        RecoveryExpander.Header = _loc.GetString("Lock.RecoveryHeader", "Unlock with Recovery Key");
        RecoveryKeyBox.PlaceholderText = _loc.GetString("Lock.RecoveryPlaceholder", "XXXX-XXXX-XXXX-XXXX");
        RecoveryUnlockButton.Text = _loc.GetString("Lock.RecoverySubmit", "Verify & Unlock");
    }

    private void OnPinChanged(object sender, RoutedEventArgs e)
    {
        ViewModel.PinInput = PinBox.Password;
        UpdateActionButtonsState();
    }

    private void OnTogglePinRevealClick(object sender, RoutedEventArgs e)
    {
        var reveal = PinBox.PasswordRevealMode != PasswordRevealMode.Visible;
        PinBox.PasswordRevealMode = reveal ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden;
        PinRevealIcon.Glyph = reveal ? "\uED1A" : "\uE7B3";
        var tip = _loc.GetString(reveal ? "Common.HidePassword" : "Common.ShowPassword", reveal ? "Ẩn mật khẩu" : "Hiện mật khẩu");
        ToolTipService.SetToolTip(PinRevealButton, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PinRevealButton, tip);
    }

    private async void OnPinKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            await SubmitPinUnlockAsync();
        }
    }

    private async void OnUnlockPinClick(object sender, RoutedEventArgs e)
    {
        await SubmitPinUnlockAsync();
    }

    private async Task SubmitPinUnlockAsync()
    {
        if (ViewModel.IsBusy || ViewModel.SelectedVault is null)
        {
            return;
        }

        var pin = PinBox.Password;
        ViewModel.PinInput = pin;
        var unlocked = await ViewModel.UnlockWithPinAsync(pin);
        PinBox.Password = string.Empty;
        if (!unlocked && ViewModel.HasPinConfigured && !ViewModel.IsLockedOut)
        {
            PinBox.Focus(FocusState.Programmatic);
        }
    }

    private async void OnWindowsHelloClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.UnlockWithWindowsHelloAsync();
    }

    private async void OnRecoveryUnlockClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.UnlockWithRecoveryKeyAsync();
    }

    private async void OnCreateVaultClick(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Header = _loc.GetString("Vault.NameHeader", "Vault Name"),
            PlaceholderText = _loc.GetString("Vault.NamePlaceholder", "Personal, Family, Business...")
        };
        var currencyCombo = new ComboBox
        {
            Header = _loc.GetString("Vault.CurrencyHeader", "Base Currency"),
            ItemsSource = new[] { "VND", "USD" },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var templateCombo = new ComboBox
        {
            Header = _loc.GetString("Vault.TemplateHeader", "Mẫu khởi tạo"),
            ItemsSource = new[] { "Cá nhân mặc định (Tiền mặt + Ngân hàng)", "Gia đình (Tiền mặt + Chung + Tiết kiệm)", "Trống" },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var pinBox = new PasswordBox
        {
            Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["LedgerPasswordBoxStyle"],
            Header = _loc.GetString("Vault.InitialPinHeader", "Mã PIN 6 số (bắt buộc)"),
            MaxLength = 6,
            PasswordRevealMode = PasswordRevealMode.Peek
        };
        var confirmPinBox = new PasswordBox
        {
            Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["LedgerPasswordBoxStyle"],
            Header = _loc.GetString("Lock.ConfirmPin", "Nhập lại mã PIN mới"),
            MaxLength = 6,
            PasswordRevealMode = PasswordRevealMode.Peek
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 360 };
        panel.Children.Add(nameBox);
        panel.Children.Add(currencyCombo);
        panel.Children.Add(templateCombo);
        panel.Children.Add(PasswordInputHelper.WrapWithRevealToggle(pinBox));
        panel.Children.Add(PasswordInputHelper.WrapWithRevealToggle(confirmPinBox));

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Vault.CreateTitle", "Create New Vault"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Confirm"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

        void UpdateCreateEnabled()
        {
            var validName = !string.IsNullOrWhiteSpace(nameBox.Text);
            var pin = pinBox.Password;
            var confirm = confirmPinBox.Password;
            var validPin = pin.Length == 6 && pin.All(char.IsDigit) && string.Equals(pin, confirm, StringComparison.Ordinal);
            dialog.IsPrimaryButtonEnabled = validName && validPin;
        }
        nameBox.TextChanged += (_, _) => UpdateCreateEnabled();
        pinBox.PasswordChanged += (_, _) => UpdateCreateEnabled();
        confirmPinBox.PasswordChanged += (_, _) => UpdateCreateEnabled();

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var currency = currencyCombo.SelectedItem as string ?? "VND";
        var res = await ViewModel.CreateVaultAsync(
            nameBox.Text.Trim(),
            currency,
            string.IsNullOrWhiteSpace(pinBox.Password) ? null : pinBox.Password);

        if (res.IsSuccess && res.Value is not null)
        {
            await SeedVaultTemplateAccountsAsync(res.Value.Vault.Id, currency, templateCombo.SelectedIndex);
            await ShowRecoveryKeyOnceDialogAsync(res.Value.RecoveryKeyFormatted);
        }
    }

    private async Task SeedVaultTemplateAccountsAsync(string vaultId, string currency, int templateIndex)
    {
        if (templateIndex == 2)
        {
            return;
        }

        if (templateIndex == 1)
        {
            await _accountService.CreateAccountAsync(new CreateAccountRequest(vaultId, "Tiền mặt gia đình", AccountType.Asset, AccountSubType.Cash, currency, true, 0));
            await _accountService.CreateAccountAsync(new CreateAccountRequest(vaultId, "Tài khoản chung", AccountType.Asset, AccountSubType.Bank, currency, true, 0));
            await _accountService.CreateAccountAsync(new CreateAccountRequest(vaultId, "Quỹ dự phòng", AccountType.Asset, AccountSubType.Savings, currency, true, 0));
        }
        else
        {
            await _accountService.CreateAccountAsync(new CreateAccountRequest(vaultId, "Tiền mặt", AccountType.Asset, AccountSubType.Cash, currency, true, 0));
            await _accountService.CreateAccountAsync(new CreateAccountRequest(vaultId, "Ngân hàng chính", AccountType.Asset, AccountSubType.Bank, currency, true, 0));
        }
    }

    private async void OnForgotPinClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedVault is null)
        {
            return;
        }

        var rKeyBox = new TextBox
        {
            Header = _loc.GetString("Lock.RecoveryHeader", "Recovery Key"),
            PlaceholderText = "XXXXXXX-XXXXXXX-...",
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas")
        };
        var newPinBox = new PasswordBox
        {
            Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["LedgerPasswordBoxStyle"],
            Header = _loc.GetString("Lock.NewPin", "Mã PIN mới (6 chữ số)"),
            MaxLength = 6,
            PasswordRevealMode = PasswordRevealMode.Peek
        };
        var confirmPinBox = new PasswordBox
        {
            Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["LedgerPasswordBoxStyle"],
            Header = _loc.GetString("Lock.ConfirmPin", "Nhập lại mã PIN mới"),
            MaxLength = 6,
            PasswordRevealMode = PasswordRevealMode.Peek
        };
        var errText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        if (ThemeService.ResolveBrush("Brush.Status.Expense", ActualTheme) is Microsoft.UI.Xaml.Media.Brush errBrush)
        {
            errText.Foreground = errBrush;
        }

        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(rKeyBox);
        panel.Children.Add(PasswordInputHelper.WrapWithRevealToggle(newPinBox));
        panel.Children.Add(PasswordInputHelper.WrapWithRevealToggle(confirmPinBox));
        panel.Children.Add(errText);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Lock.ForgotPinTitle", "Khôi phục mã PIN bằng Recovery Key"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Lock.ResetPinConfirm", "Đặt lại PIN & Mở khóa"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        void Validate()
        {
            dlg.IsPrimaryButtonEnabled =
                !string.IsNullOrWhiteSpace(rKeyBox.Text)
                && newPinBox.Password.Length == 6 && newPinBox.Password.All(char.IsDigit)
                && string.Equals(newPinBox.Password, confirmPinBox.Password, StringComparison.Ordinal);
        }
        rKeyBox.TextChanged += (_, _) => Validate();
        newPinBox.PasswordChanged += (_, _) => Validate();
        confirmPinBox.PasswordChanged += (_, _) => Validate();

        dlg.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var unwrap = await _vaultCrypto.UnwrapMasterKeyWithRecoveryKeyAsync(ViewModel.SelectedVault.Id, rKeyBox.Text.Trim());
                if (!unwrap.IsSuccess || unwrap.Value is null)
                {
                    errText.Text = _loc.GetString("Error.Crypto.InvalidRecoveryKey", "Recovery Key không hợp lệ.");
                    errText.Visibility = Visibility.Visible;
                    args.Cancel = true;
                    return;
                }

                System.Security.Cryptography.CryptographicOperations.ZeroMemory(unwrap.Value);
                var unlockRes = await _appLockService.UnlockWithRecoveryKeyAsync(ViewModel.SelectedVault.Id, rKeyBox.Text.Trim());
                if (!unlockRes.IsSuccess)
                {
                    errText.Text = _loc.GetString("Error.Crypto.InvalidRecoveryKey", "Không thể mở khóa bằng Recovery Key.");
                    errText.Visibility = Visibility.Visible;
                    args.Cancel = true;
                    return;
                }

                await _appLockService.SetPinAsync(ViewModel.SelectedVault.Id, newPinBox.Password, currentPin: null);
            }
            finally
            {
                deferral.Complete();
            }
        };

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            OnVaultUnlocked(this, EventArgs.Empty);
        }
    }

    private async Task ShowRecoveryKeyOnceDialogAsync(string recoveryKey)
    {
        var keyText = new TextBox
        {
            Text = recoveryKey,
            IsReadOnly = true,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas")
        };

        var copyBtn = new Button
        {
            Content = _loc.GetString("Vault.CopyRecoveryKey", "Copy Recovery Key"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        copyBtn.Click += (_, _) =>
        {
            var package = new DataPackage();
            package.SetText(recoveryKey);
            Clipboard.SetContent(package);
        };

        var confirmCheck = new CheckBox
        {
            Content = _loc.GetString("Vault.SavedRecoveryConfirm", "I have saved this Recovery Key in a safe place outside this computer.")
        };

        var panel = new StackPanel { Spacing = 12, MaxWidth = 460 };
        panel.Children.Add(new TextBlock
        {
            Text = _loc.GetString("Vault.RecoveryOnceNotice", "This Recovery Key is displayed only once. You will need it to recover your Vault if Windows is reinstalled."),
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(keyText);
        panel.Children.Add(copyBtn);
        panel.Children.Add(confirmCheck);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Vault.RecoveryModalTitle", "Save Your Recovery Key"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Close", "Close"),
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

        confirmCheck.Checked += (_, _) => dialog.IsPrimaryButtonEnabled = true;
        confirmCheck.Unchecked += (_, _) => dialog.IsPrimaryButtonEnabled = false;

        await dialog.ShowAsync();
    }

    private async void OnSetPinClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedVault is null)
        {
            return;
        }

        var hasPin = ViewModel.HasPinConfigured;
        var currentPinBox = new PasswordBox
        {
            Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["LedgerPasswordBoxStyle"],
            Header = _loc.GetString("Lock.CurrentPin", "Mã PIN hiện tại"),
            MaxLength = 6,
            Visibility = hasPin ? Visibility.Visible : Visibility.Collapsed
        };
        var newPinBox = new PasswordBox
        {
            Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["LedgerPasswordBoxStyle"],
            Header = _loc.GetString("Lock.NewPin", "Mã PIN mới (6 chữ số)"),
            MaxLength = 6
        };
        var confirmPinBox = new PasswordBox
        {
            Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["LedgerPasswordBoxStyle"],
            Header = _loc.GetString("Lock.ConfirmPin", "Nhập lại mã PIN mới"),
            MaxLength = 6
        };
        var validationText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        if (ThemeService.ResolveBrush("Brush.Status.Expense", ActualTheme) is Microsoft.UI.Xaml.Media.Brush errBrush)
        {
            validationText.Foreground = errBrush;
        }

        var panel = new StackPanel { Spacing = 12, MinWidth = 340 };
        panel.Children.Add(PasswordInputHelper.WrapWithRevealToggle(currentPinBox));
        panel.Children.Add(PasswordInputHelper.WrapWithRevealToggle(newPinBox));
        panel.Children.Add(PasswordInputHelper.WrapWithRevealToggle(confirmPinBox));
        panel.Children.Add(validationText);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Lock.SetPin", "Đặt / Đổi mã PIN"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Xác nhận"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

        void UpdateSetPinEnabled()
        {
            var currentOk = !hasPin || currentPinBox.Password.Length == 6;
            var newOk = newPinBox.Password.Length == 6 && newPinBox.Password.All(char.IsDigit);
            var matchOk = string.Equals(newPinBox.Password, confirmPinBox.Password, StringComparison.Ordinal);
            dialog.IsPrimaryButtonEnabled = currentOk && newOk && matchOk;
        }
        currentPinBox.PasswordChanged += (_, _) => UpdateSetPinEnabled();
        newPinBox.PasswordChanged += (_, _) => UpdateSetPinEnabled();
        confirmPinBox.PasswordChanged += (_, _) => UpdateSetPinEnabled();

        dialog.PrimaryButtonClick += (_, args) =>
        {
            var newPin = newPinBox.Password;
            var confirmPin = confirmPinBox.Password;
            if (hasPin && string.IsNullOrWhiteSpace(currentPinBox.Password))
            {
                validationText.Text = _loc.GetString("Lock.CurrentPinRequired", "Vui lòng nhập mã PIN hiện tại.");
                validationText.Visibility = Visibility.Visible;
                args.Cancel = true;
                return;
            }
            if (newPin.Length != 6 || !newPin.All(char.IsDigit))
            {
                validationText.Text = _loc.GetString("Lock.PinMustBe6Digits", "Mã PIN phải gồm đúng 6 chữ số (0-9).");
                validationText.Visibility = Visibility.Visible;
                args.Cancel = true;
                return;
            }
            if (!string.Equals(newPin, confirmPin, StringComparison.Ordinal))
            {
                validationText.Text = _loc.GetString("Lock.PinMismatch", "Mã PIN xác nhận không khớp.");
                validationText.Visibility = Visibility.Visible;
                args.Cancel = true;
                return;
            }
            validationText.Visibility = Visibility.Collapsed;
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.SetOrChangePinAsync(newPinBox.Password, hasPin ? currentPinBox.Password : null);
        }
    }

    private async void OnDeleteVaultClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedVault is null || ViewModel.Vaults.Count <= 1)
        {
            return;
        }

        var vault = ViewModel.SelectedVault;
        var hasPin = ViewModel.HasPinConfigured;

        var verifyBox = hasPin
            ? (Control)new PasswordBox
            {
                Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["LedgerPasswordBoxStyle"],
                Header = _loc.GetString("Lock.DeleteVaultPinPrompt", "Nhập mã PIN hiện tại của két để xác nhận xóa vĩnh viễn:"),
                MaxLength = 6,
                PasswordRevealMode = PasswordRevealMode.Peek
            }
            : new TextBox { Header = string.Format(_loc.GetString("Lock.DeleteVaultNamePrompt", "Gõ đúng tên két \"{0}\" để xác nhận xóa vĩnh viễn:"), vault.Name), PlaceholderText = vault.Name };

        var errText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        if (ThemeService.ResolveBrush("Brush.Status.Expense", ActualTheme) is Microsoft.UI.Xaml.Media.Brush errBrush)
        {
            errText.Foreground = errBrush;
        }

        var panel = new StackPanel { Spacing = 10, MinWidth = 360 };
        panel.Children.Add(new TextBlock
        {
            Text = _loc.GetString("Vault.DeleteMessage", "Xóa vĩnh viễn két này và toàn bộ dữ liệu mã hóa cục bộ? Thao tác không thể hoàn tác."),
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(verifyBox is PasswordBox vpw ? PasswordInputHelper.WrapWithRevealToggle(vpw) : verifyBox);
        panel.Children.Add(errText);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Vault.DeleteTitle", "Xóa két"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Delete", "Xóa vĩnh viễn"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (verifyBox is PasswordBox pw)
        {
            pw.PasswordChanged += (_, _) => dlg.IsPrimaryButtonEnabled = pw.Password.Length == 6;
        }
        else if (verifyBox is TextBox tb)
        {
            tb.TextChanged += (_, _) => dlg.IsPrimaryButtonEnabled = string.Equals(tb.Text?.Trim(), vault.Name, StringComparison.Ordinal);
        }

        dlg.PrimaryButtonClick += async (_, args) =>
        {
            if (verifyBox is PasswordBox p)
            {
                var deferral = args.GetDeferral();
                try
                {
                    var verify = await _appLockService.VerifyPinOnlyAsync(vault.Id, p.Password);
                    if (!verify.IsSuccess)
                    {
                        errText.Text = _loc.GetString("Error.Crypto.InvalidPin", "Mã PIN không đúng.");
                        errText.Visibility = Visibility.Visible;
                        args.Cancel = true;
                    }
                }
                finally
                {
                    deferral.Complete();
                }
            }
        };

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.DeleteSelectedVaultAsync();
        }
    }
}
