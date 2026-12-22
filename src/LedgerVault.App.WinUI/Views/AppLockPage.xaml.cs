using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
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

    public AppLockPage()
    {
        ViewModel = App.Services.GetRequiredService<AppLockViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ViewModel.VaultUnlocked += OnVaultUnlocked;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppLockViewModel.HasPinConfigured))
        {
            DispatcherQueue.TryEnqueue(UpdateUnlockButtonLabel);
        }
    }

    private void UpdateUnlockButtonLabel()
    {
        UnlockButton.Text = ViewModel.HasPinConfigured
            ? _loc.GetString("Lock.UnlockButton", "Mở khóa")
            : _loc.GetString("Lock.OpenVaultButton", "Vào két");
        PinBox.IsEnabled = ViewModel.HasPinConfigured && !ViewModel.IsLockedOut;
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
        ViewModel.Dispose();
    }

    private void ApplyLocalizedText()
    {
        TitleText.Text = _loc.GetString("Lock.Title", "Unlock Vault");
        SubtitleText.Text = _loc.GetString("Lock.Subtitle", "Local-first AES-256 encrypted workspace.");
        VaultLabel.Text = _loc.GetString("Lock.ActiveVault", "ACTIVE VAULT");
        PinLabel.Text = _loc.GetString("Lock.PinLabel", "6-DIGIT PIN");
        UpdateUnlockButtonLabel();
        HelloLabel.Text = _loc.GetString("Lock.WindowsHello", "Windows Hello");
        SetPinLabel.Text = _loc.GetString("Lock.SetPin", "Set / Change PIN");
        RecoveryExpander.Header = _loc.GetString("Lock.RecoveryHeader", "Unlock with Recovery Key");
        RecoveryKeyBox.PlaceholderText = _loc.GetString("Lock.RecoveryPlaceholder", "XXXXXXX-XXXXXXX-...");
        RecoveryUnlockButton.Text = _loc.GetString("Lock.RecoverySubmit", "Verify & Unlock");
    }

    private void OnPinChanged(object sender, RoutedEventArgs e)
    {
        ViewModel.PinInput = PinBox.Password;
    }

    private async void OnPinKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            await ViewModel.UnlockWithPinAsync();
            PinBox.Password = string.Empty;
        }
    }

    private async void OnUnlockPinClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.UnlockWithPinAsync();
        PinBox.Password = string.Empty;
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
        var pinBox = new PasswordBox
        {
            Header = _loc.GetString("Vault.InitialPinHeader", "Optional 6-digit PIN"),
            MaxLength = 6
        };

        var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
        panel.Children.Add(nameBox);
        panel.Children.Add(currencyCombo);
        panel.Children.Add(pinBox);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Vault.CreateTitle", "Create New Vault"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Confirm"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var res = await ViewModel.CreateVaultAsync(
            nameBox.Text,
            currencyCombo.SelectedItem as string ?? "VND",
            string.IsNullOrWhiteSpace(pinBox.Password) ? null : pinBox.Password);

        if (res.IsSuccess && res.Value is not null)
        {
            await ShowRecoveryKeyOnceDialogAsync(res.Value.RecoveryKeyFormatted);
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
        panel.Children.Add(currentPinBox);
        panel.Children.Add(newPinBox);
        panel.Children.Add(confirmPinBox);
        panel.Children.Add(validationText);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Lock.SetPin", "Đặt / Đổi mã PIN"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Xác nhận"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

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
        if (ViewModel.SelectedVault is null)
        {
            return;
        }

        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Vault.DeleteTitle", "Delete Vault"),
            _loc.GetString("Vault.DeleteMessage", "Permanently delete this vault and all local encrypted data?"),
            DialogVariant.Danger);

        if (confirmed)
        {
            await ViewModel.DeleteSelectedVaultAsync();
        }
    }
}
