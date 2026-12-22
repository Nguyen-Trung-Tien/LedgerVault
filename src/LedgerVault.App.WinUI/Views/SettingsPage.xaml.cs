using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class SettingsPage : Page
{
    private const string DirtyKey = "settings";
    public SettingsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly DirtyStateService _dirtyStateService;
    private readonly ToastNotificationService _toast;
    private bool _isInitializing;
    private string _activeSection = "general";
    private bool _logsLoaded;
    private bool _aboutLoaded;

    public SettingsPage()
    {
        ViewModel = App.Services.GetRequiredService<SettingsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _dirtyStateService = App.Services.GetRequiredService<DirtyStateService>();
        _toast = App.Services.GetRequiredService<ToastNotificationService>();
        InitializeComponent();
        ApplyLocalizedText();

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _isInitializing = true;
        try
        {
            await ViewModel.LoadAsync();
            SelectComboByTag(LanguageCombo, ViewModel.SelectedLanguage);
            SelectComboByTag(ThemeCombo, ViewModel.SelectedThemeMode);
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.HasStatusMessage) && ViewModel.HasStatusMessage && !string.IsNullOrWhiteSpace(ViewModel.StatusMessage))
        {
            _toast.ShowSuccess(ViewModel.StatusMessage);
            ViewModel.HasStatusMessage = false;
        }
        else if (e.PropertyName == nameof(SettingsViewModel.HasError) && ViewModel.HasError && !string.IsNullOrWhiteSpace(ViewModel.ErrorMessage))
        {
            _toast.ShowError(_loc.GetString("Error.Internal.Unexpected", "Lỗi"), ViewModel.ErrorMessage);
            ViewModel.HasError = false;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _loc.LanguageChanged -= OnLanguageChanged;
        _dirtyStateService.Clear(DirtyKey);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string section && !string.IsNullOrWhiteSpace(section))
        {
            SelectSection(section);
        }
    }

    public void SelectSection(string sectionKey)
    {
        _activeSection = sectionKey switch
        {
            "vaults" or "backup" or "logs" or "about" => sectionKey,
            _ => "general"
        };

        GeneralSectionPanel.Visibility = _activeSection == "general" ? Visibility.Visible : Visibility.Collapsed;
        VaultsSectionPanel.Visibility = _activeSection == "vaults" ? Visibility.Visible : Visibility.Collapsed;
        BackupSectionPanel.Visibility = _activeSection == "backup" ? Visibility.Visible : Visibility.Collapsed;
        LogsFrame.Visibility = _activeSection == "logs" ? Visibility.Visible : Visibility.Collapsed;
        AboutFrame.Visibility = _activeSection == "about" ? Visibility.Visible : Visibility.Collapsed;
        SaveSettingsButton.Visibility = _activeSection == "general" ? Visibility.Visible : Visibility.Collapsed;

        if (_activeSection == "logs" && !_logsLoaded)
        {
            _logsLoaded = true;
            LogsFrame.Navigate(typeof(LogsDiagnosticsPage));
        }

        if (_activeSection == "about" && !_aboutLoaded)
        {
            _aboutLoaded = true;
            AboutFrame.Navigate(typeof(AboutPage));
        }

        SettingsSectionBar.SelectKey(_activeSection, raiseEvent: false);
    }

    private void OnSectionChanged(object? sender, string key) => SelectSection(key);

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _dirtyStateService.Clear(DirtyKey);
    }

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Settings.Title", "Cài đặt hệ thống");
        PageShell.Subtitle = _loc.GetString("Settings.Subtitle", "Tùy chọn chung, quản lý Đa két, sao lưu mã hóa, nhật ký chẩn đoán & cập nhật.");
        SaveSettingsText.Text = _loc.GetString("Common.Save", "Lưu");

        SettingsSectionBar.SetOptions(
        [
            new("general", _loc.GetString("Settings.Tab.General", "Chung")),
            new("vaults", _loc.GetString("Settings.Tab.Vaults", "Đa két")),
            new("backup", _loc.GetString("Settings.Tab.Backup", "Sao lưu & Bảo mật")),
            new("logs", _loc.GetString("Nav.Logs", "Nhật ký & Chẩn đoán")),
            new("about", _loc.GetString("Nav.About", "Giới thiệu & Cập nhật"))
        ], _activeSection);

        GeneralHeading.Text = _loc.GetString("Settings.General", "Tùy chọn chung");
        LanguageCombo.Header = _loc.GetString("Settings.Language", "Ngôn ngữ");
        ThemeCombo.Header = _loc.GetString("Settings.Theme", "Giao diện");
        AutoLockBox.Header = _loc.GetString("Settings.AutoLockMinutes", "Tự khóa sau (phút, 0 = tắt)");
        PrivacyDefaultToggle.Header = _loc.GetString("Settings.DefaultPrivacyMask", "Ẩn số tiền khi mở app");

        VaultsHeading.Text = _loc.GetString("Settings.MultiVault", "Danh sách Két (Vaults)");
        OpenFolderText.Text = _loc.GetString("ErrorFallback.OpenDataFolder", "Mở thư mục");
        CreateVaultText.Text = _loc.GetString("Settings.CreateVault", "Tạo két mới");

        BackupHeading.Text = _loc.GetString("Settings.BackupExport", "Bảo mật, Sao lưu & Xuất dữ liệu");
        BackupDescription.Text = _loc.GetString("Settings.BackupDesc", "Tạo bản sao lưu .lvbackup mã hóa AES-256-GCM độc lập với Windows DPAPI, hoặc xuất sổ cái ra CSV.");
        CreateBackupText.Text = _loc.GetString("Settings.CreateBackupBtn", "Tạo .lvbackup");
        RestoreBackupText.Text = _loc.GetString("Settings.RestoreBackupBtn", "Khôi phục .lvbackup");
        ExportCsvText.Text = _loc.GetString("Settings.ExportCsvBtn", "Xuất CSV");
        RotateRecoveryText.Text = _loc.GetString("Settings.RotateRecoveryBtn", "Đổi Recovery Key");
        AuditHeading.Text = _loc.GetString("Settings.AuditLogs", "Nhật ký kiểm toán bảo mật (Append-Only)");
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private void MarkSettingsDirty()
    {
        if (!_isInitializing)
        {
            _dirtyStateService.MarkDirty(DirtyKey, () => ViewModel.SaveGeneralSettingsAsync(XamlRoot?.Content as FrameworkElement));
        }
    }

    private void OnPreferenceEdited(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (LanguageCombo.SelectedItem is ComboBoxItem { Tag: string lang })
        {
            ViewModel.SelectedLanguage = lang;
        }
        if (ThemeCombo.SelectedItem is ComboBoxItem { Tag: string theme })
        {
            ViewModel.SelectedThemeMode = theme;
        }
        MarkSettingsDirty();
    }

    private void OnAutoLockChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => MarkSettingsDirty();
    private void OnPrivacyToggled(object sender, RoutedEventArgs e) => MarkSettingsDirty();

    private async void OnSaveGeneralClick(object sender, RoutedEventArgs e)
    {
        if (await ViewModel.SaveGeneralSettingsAsync(XamlRoot?.Content as FrameworkElement))
        {
            _dirtyStateService.Clear(DirtyKey);
        }
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e) => MainWindow.CurrentInstance?.NavigateToTag("logs");
    private void OnOpenAboutClick(object sender, RoutedEventArgs e) => MainWindow.CurrentInstance?.NavigateToTag("about");

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ViewModel.DataDirectoryPath);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = ViewModel.DataDirectoryPath,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch error.
        }
    }

    private async void OnSwitchVaultClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string vaultId })
        {
            await ViewModel.SwitchVaultAsync(vaultId);
        }
    }

    private async void OnCreateVaultClick(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox { Header = _loc.GetString("Accounts.NameField", "Name"), PlaceholderText = "Personal / Business" };
        var currCombo = new ComboBox { Header = _loc.GetString("Accounts.CurrencyField", "Base Currency"), HorizontalAlignment = HorizontalAlignment.Stretch };
        currCombo.Items.Add("VND");
        currCombo.Items.Add("USD");
        currCombo.SelectedIndex = 0;

        var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
        panel.Children.Add(nameBox);
        panel.Children.Add(currCombo);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Settings.CreateVault", "Create New Vault"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Create"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            var created = await ViewModel.CreateVaultAsync(nameBox.Text.Trim(), currCombo.SelectedItem?.ToString() ?? "VND");
            if (created is not null)
            {
                await _dialogService.ShowSuccessAsync(
                    XamlRoot,
                    _loc.GetString("Settings.VaultCreatedTitle", "Vault Created — Save Recovery Key"),
                    $"Recovery Key:\n{created.RecoveryKeyFormatted}");
            }
        }
    }

    private async void OnCreateBackupClick(object sender, RoutedEventArgs e)
    {
        var pwBox = new PasswordBox { Header = _loc.GetString("Settings.BackupPasswordPrompt", "Backup Password (min 8 chars)") };
        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Settings.CreateBackupBtn", "Create Encrypted Backup"),
            Content = pwBox,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Create"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.CreateBackupAsync(pwBox.Password);
        }
    }

    private async void OnRestoreBackupClick(object sender, RoutedEventArgs e)
    {
        var pathBox = new TextBox { Header = _loc.GetString("Settings.BackupPathField", "Backup File Path (.lvbackup)") };
        var pwBox = new PasswordBox { Header = _loc.GetString("Settings.BackupPasswordPrompt", "Backup Password") };
        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(pathBox);
        panel.Children.Add(pwBox);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Settings.RestoreBackupBtn", "Restore Encrypted Backup"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Restore"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(pathBox.Text))
        {
            await ViewModel.RestoreBackupAsync(pathBox.Text.Trim(), pwBox.Password);
        }
    }

    private async void OnExportCsvClick(object sender, RoutedEventArgs e) => await ViewModel.ExportCsvAsync();

    private async void OnRotateRecoveryClick(object sender, RoutedEventArgs e)
    {
        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Settings.RotateRecoveryBtn", "Rotate Recovery Key"),
            _loc.GetString("Settings.RotateRecoveryConfirm", "This invalidates the previous Recovery Key and generates a new one. Continue?"),
            DialogVariant.Danger);

        if (!confirmed)
        {
            return;
        }

        var newKey = await ViewModel.RotateRecoveryKeyAsync();
        if (!string.IsNullOrWhiteSpace(newKey))
        {
            await _dialogService.ShowSuccessAsync(
                XamlRoot,
                _loc.GetString("Settings.RecoveryRotated", "New Recovery Key"),
                newKey);
        }
    }
}
