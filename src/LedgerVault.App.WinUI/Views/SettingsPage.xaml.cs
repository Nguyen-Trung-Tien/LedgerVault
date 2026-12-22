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
    private bool _isInitializing;

    public SettingsPage()
    {
        ViewModel = App.Services.GetRequiredService<SettingsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _dirtyStateService = App.Services.GetRequiredService<DirtyStateService>();
        InitializeComponent();
        ApplyLocalizedText();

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

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
        _dirtyStateService.Clear(DirtyKey);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _dirtyStateService.Clear(DirtyKey);
    }

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Settings.Title", "Settings, Multi-Vault & Backup");
        PageShell.Subtitle = _loc.GetString("Settings.Subtitle", "Preferences, security policies, vaults, encrypted .lvbackup snapshots & CSV exports.");
        OpenLogsText.Text = _loc.GetString("Nav.Logs", "Logs");
        OpenAboutText.Text = _loc.GetString("Nav.About", "About");
        SaveSettingsText.Text = _loc.GetString("Common.Save", "Save");

        GeneralHeading.Text = _loc.GetString("Settings.General", "General Preferences");
        LanguageCombo.Header = _loc.GetString("Settings.Language", "Language");
        ThemeCombo.Header = _loc.GetString("Settings.Theme", "Theme");
        AutoLockBox.Header = _loc.GetString("Settings.AutoLockMinutes", "Auto-Lock Timeout (min, 0=Off)");
        PrivacyDefaultToggle.Header = _loc.GetString("Settings.DefaultPrivacyMask", "Privacy Mask on Startup");

        VaultsHeading.Text = _loc.GetString("Settings.MultiVault", "Vaults");
        OpenFolderText.Text = _loc.GetString("ErrorFallback.OpenDataFolder", "Open Folder");
        CreateVaultText.Text = _loc.GetString("Settings.CreateVault", "New Vault");

        BackupHeading.Text = _loc.GetString("Settings.BackupExport", "Security, Backup & Export");
        BackupDescription.Text = _loc.GetString("Settings.BackupDesc", "Create AES-256-GCM password-protected .lvbackup files independent of Windows DPAPI, or export ledger entries to Excel-ready CSV.");
        CreateBackupText.Text = _loc.GetString("Settings.CreateBackupBtn", "Create .lvbackup");
        RestoreBackupText.Text = _loc.GetString("Settings.RestoreBackupBtn", "Restore .lvbackup");
        ExportCsvText.Text = _loc.GetString("Settings.ExportCsvBtn", "Export CSV");
        RotateRecoveryText.Text = _loc.GetString("Settings.RotateRecoveryBtn", "Rotate Recovery Key");
        AuditHeading.Text = _loc.GetString("Settings.AuditLogs", "Security Audit Log (Append-Only)");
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
