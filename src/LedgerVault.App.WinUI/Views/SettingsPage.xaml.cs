using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Controls.UI;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class SettingsPage : Page, IPageShortcutTarget
{
    public void OnSaveShortcut()
    {
        if (_activeSection == "general")
        {
            OnSaveGeneralClick(this, new RoutedEventArgs());
        }
    }

    public void OnFocusSearchShortcut()
    {
        if (_activeSection == "logs" && LogsFrame.Content is IPageShortcutTarget logsTarget)
        {
            logsTarget.OnFocusSearchShortcut();
        }
    }

    public void OnRefreshShortcut()
    {
        if (_activeSection == "logs" && LogsFrame.Content is IPageShortcutTarget logsTarget)
        {
            logsTarget.OnRefreshShortcut();
        }
        else
        {
            _ = ViewModel.LoadAsync();
        }
    }
    private sealed record SettingsSnapshot(
        string Language,
        string ThemeMode,
        int AutoLockMinutes,
        bool DefaultPrivacyMask,
        bool AskVaultOnStartup);

    private const string DirtyKey = "settings";
    public SettingsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly DirtyStateService _dirtyStateService;
    private readonly ToastNotificationService _toast;
    private bool _isInitializing;
    private SettingsSnapshot? _savedSnapshot;
    private string _activeSection = "general";
    private bool _logsLoaded;
    private bool _aboutLoaded;
    private bool _openCreateVaultOnLoaded;

    public SettingsPage()
    {
        NavigationCacheMode = NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<SettingsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _dirtyStateService = App.Services.GetRequiredService<DirtyStateService>();
        _toast = App.Services.GetRequiredService<ToastNotificationService>();
        InitializeComponent();
        AutoLockBox.Minimum = 0m;
        AutoLockBox.Maximum = 120m;
        AutoLockBox.Step = 1m;
        AutoLockBox.DefaultValue = 0m;
        ApplyLocalizedText();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ActualThemeChanged -= OnActualThemeChanged;
        ActualThemeChanged += OnActualThemeChanged;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        _loc.LanguageChanged -= OnLanguageChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        _isInitializing = true;
        try
        {
            await ViewModel.LoadAsync();
            SelectComboByTag(LanguageCombo, ViewModel.SelectedLanguage);
            SelectComboByTag(ThemeCombo, ViewModel.SelectedThemeMode);
            AutoLockBox.Value = ViewModel.AutoLockMinutes;
            CaptureSavedSnapshot();
            _dirtyStateService.Clear(DirtyKey);
            UpdatePinLockUi();
        }
        finally
        {
            // Defer clearing _isInitializing until WinUI 3 finishes dispatching initial x:Bind / SelectionChanged events.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                CaptureSavedSnapshot();
                _dirtyStateService.Clear(DirtyKey);
                _isInitializing = false;
            });
        }

        if (_openCreateVaultOnLoaded)
        {
            _openCreateVaultOnLoaded = false;
            _ = ShowCreateVaultDialogAsync();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.HasStatusMessage) && ViewModel.HasStatusMessage && !string.IsNullOrWhiteSpace(ViewModel.StatusMessage))
        {
            _toast.ShowSuccess(ViewModel.StatusMessage);
            ViewModel.HasStatusMessage = false;
        }
        else if (e.PropertyName == nameof(SettingsViewModel.HasPinConfigured))
        {
            DispatcherQueue.TryEnqueue(UpdatePinLockUi);
        }
        else if (e.PropertyName == nameof(SettingsViewModel.HasError) && ViewModel.HasError && !string.IsNullOrWhiteSpace(ViewModel.ErrorMessage))
        {
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Lỗi"), ViewModel.ErrorMessage);
            ViewModel.HasError = false;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _loc.LanguageChanged -= OnLanguageChanged;
        ActualThemeChanged -= OnActualThemeChanged;
        _dirtyStateService.Clear(DirtyKey);
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args) =>
        DispatcherQueue.TryEnqueue(UpdatePinLockUi);

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string section && !string.IsNullOrWhiteSpace(section))
        {
            if (string.Equals(section, "vaults:create", StringComparison.OrdinalIgnoreCase))
            {
                SelectSection("vaults");
                if (IsLoaded)
                {
                    _ = ShowCreateVaultDialogAsync();
                }
                else
                {
                    _openCreateVaultOnLoaded = true;
                }
            }
            else
            {
                SelectSection(section);
            }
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
            LogsFrame.Navigate(typeof(LogsDiagnosticsPage), "embedded");
        }

        if (_activeSection == "about" && !_aboutLoaded)
        {
            _aboutLoaded = true;
            AboutFrame.Navigate(typeof(AboutPage));
        }

        SettingsSectionBar.SelectKey(_activeSection, raiseEvent: false);
    }

    private void OnSectionChanged(object? sender, string key) => SelectSection(key);

    private void OnSwitchVaultTextLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock tb)
        {
            tb.Text = _loc.GetString("Settings.SwitchVaultBtn", "Chuyển két");
        }
    }

    private void OnBackupsPageChanged(object? sender, int page) => ViewModel.SetBackupsPage(page);
    private void OnBackupsPageSizeChanged(object? sender, int pageSize) => ViewModel.SetBackupsPageSize(pageSize);
    private void OnAuditsPageChanged(object? sender, int page) => ViewModel.SetAuditsPage(page);
    private void OnAuditsPageSizeChanged(object? sender, int pageSize) => ViewModel.SetAuditsPageSize(pageSize);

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

        GeneralHeading.Text = _loc.GetString("Settings.General", "Hiển thị & Ngôn ngữ");
        LanguageLabel.Text = _loc.GetString("Settings.Language", "Ngôn ngữ");
        LanguageDesc.Text = _loc.GetString("Settings.LanguageDesc", "Ngôn ngữ hiển thị của toàn bộ ứng dụng và báo cáo.");
        ThemeLabel.Text = _loc.GetString("Settings.Theme", "Giao diện");
        ThemeDesc.Text = _loc.GetString("Settings.ThemeDesc", "Chủ đề Sáng (Warm Paper), Tối (Obsidian) hoặc tự động theo Windows.");
        foreach (var item in ThemeCombo.Items.OfType<ComboBoxItem>())
        {
            item.Content = (item.Tag as string) switch
            {
                "Light" => _loc.GetString("Settings.ThemeOptionLight", "Sáng (Warm Paper)"),
                "Dark" => _loc.GetString("Settings.ThemeOptionDark", "Tối (Obsidian)"),
                _ => _loc.GetString("Settings.ThemeOptionSystem", "Hệ thống (System)")
            };
        }

        SecurityStartupHeading.Text = _loc.GetString("Settings.SecurityStartupHeading", "Bảo mật & Khởi động");
        AutoLockLabel.Text = _loc.GetString("Settings.AutoLockLabel", "Tự khóa sau khi không thao tác");
        AutoLockDesc.Text = _loc.GetString("Settings.AutoLockDesc", "Nhập 0 để tắt tự khóa; khuyến nghị 3–15 phút.");
        AutoLockBox.Suffix = _loc.GetString("Settings.MinutesUnit", "phút");
        AutoLockBox.SetPresets(0, 1, 3, 5, 15, 30);

        var onLabel = _loc.GetString("Common.On", "Bật");
        var offLabel = _loc.GetString("Common.Off", "Tắt");
        PrivacyDefaultLabel.Text = _loc.GetString("Settings.DefaultPrivacyMask", "Ẩn số tiền khi mở app");
        PrivacyDefaultDesc.Text = _loc.GetString("Settings.DefaultPrivacyMaskDesc", "Che mờ số dư và tổng tài sản mặc định khi khởi động (Ctrl+Shift+M).");
        PrivacyDefaultToggle.OnContent = onLabel;
        PrivacyDefaultToggle.OffContent = offLabel;

        AskVaultLabel.Text = _loc.GetString("Settings.AskVaultOnStartup", "Hỏi chọn két khi mở ứng dụng");
        AskVaultDesc.Text = _loc.GetString("Settings.AskVaultOnStartupDesc", "Hiển thị danh sách két mỗi lần mở app thay vì vào thẳng két gần nhất.");
        AskVaultOnStartupToggle.OnContent = onLabel;
        AskVaultOnStartupToggle.OffContent = offLabel;

        ResetDefaultsLabel.Text = _loc.GetString("Settings.ResetDefaultsLabel", "Đặt lại tùy chọn mặc định");
        ResetDefaultsDesc.Text = _loc.GetString("Settings.ResetDefaultsDesc", "Khôi phục Ngôn ngữ, Giao diện, Tự khóa (3 phút) và các công tắc về mặc định. Không xóa dữ liệu két.");
        ResetDefaultsBtnText.Text = _loc.GetString("Settings.ResetDefaultsBtn", "Đặt lại mặc định");

        VaultsHeading.Text = _loc.GetString("Settings.MultiVault", "Danh sách Két (Vaults)");
        OpenFolderText.Text = _loc.GetString("ErrorFallback.OpenDataFolder", "Mở thư mục");
        CreateVaultText.Text = _loc.GetString("Settings.CreateVault", "Tạo két mới");

        PinLockHeading.Text = _loc.GetString("Settings.PinLockHeading", "Khóa ứng dụng bằng mã PIN");
        PinLockDescription.Text = _loc.GetString("Settings.PinLockDesc", "Bảo vệ sổ tài chính bằng mã PIN 6 chữ số (mã hóa PBKDF2-HMAC-SHA512 + DPAPI). Tự động khóa khi khởi động, khi không thao tác theo thời gian cài đặt, hoặc bấm Ctrl+L.");
        LockNowButtonText.Text = _loc.GetString("Settings.LockNow", "Khóa ngay (Ctrl+L)");
        RemovePinButtonText.Text = _loc.GetString("Settings.RemovePin", "Tắt mã PIN");
        UpdatePinLockUi();

        BackupHeading.Text = _loc.GetString("Settings.BackupExport", "Bảo mật, Sao lưu & Xuất dữ liệu");
        BackupDescription.Text = _loc.GetString("Settings.BackupDesc", "Tạo bản sao lưu .lvbackup mã hóa AES-256-GCM (gồm DB, manifest SHA-256 và hóa đơn), hoặc xuất sổ cái ra CSV/Excel/PDF.");
        CreateBackupText.Text = _loc.GetString("Settings.CreateBackupBtn", "Tạo .lvbackup");
        RestoreBackupText.Text = _loc.GetString("Settings.RestoreBackupBtn", "Khôi phục .lvbackup");
        ExportCsvText.Text = _loc.GetString("Settings.ExportCsvBtn", "Xuất CSV");
        ExportExcelText.Text = _loc.GetString("Settings.ExportExcelBtn", "Xuất Excel");
        ExportPdfText.Text = _loc.GetString("Settings.ExportPdfBtn", "Xuất PDF");
        RotateRecoveryText.Text = _loc.GetString("Settings.RotateRecoveryBtn", "Đổi Recovery Key");
        RecentBackupsHeading.Text = _loc.GetString("Settings.RecentBackups", "Bản sao lưu gần đây");
        BackupsPaginationBar.UnitLabel = _loc.GetString("Settings.BackupsPaginationUnit", "bản sao lưu");
        AuditHeading.Text = _loc.GetString("Settings.AuditLogs", "Nhật ký kiểm toán bảo mật (Append-Only)");
        ColHeaderAuditEvent.Text = _loc.GetString("Settings.AuditColEvent", "MÃ SỰ KIỆN");
        ColHeaderAuditTime.Text = _loc.GetString("Settings.AuditColTime", "THỜI GIAN");
        AuditsPaginationBar.UnitLabel = _loc.GetString("Settings.AuditsPaginationUnit", "sự kiện");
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

    private void CaptureSavedSnapshot()
    {
        _savedSnapshot = new SettingsSnapshot(
            Language: ViewModel.SelectedLanguage,
            ThemeMode: ViewModel.SelectedThemeMode,
            AutoLockMinutes: Math.Clamp(ViewModel.AutoLockMinutes, 0, 120),
            DefaultPrivacyMask: ViewModel.DefaultPrivacyMask,
            AskVaultOnStartup: ViewModel.AskVaultOnStartup);
    }

    private void EvaluateDirtyState()
    {
        if (_isInitializing || _savedSnapshot is null)
        {
            return;
        }

        var currentLang = (LanguageCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? ViewModel.SelectedLanguage;
        var currentTheme = (ThemeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? ViewModel.SelectedThemeMode;
        var currentAutoLock = Math.Clamp(AutoLockBox.IntValue, 0, 120);
        var currentPrivacy = PrivacyDefaultToggle.IsOn;
        var currentAskVault = AskVaultOnStartupToggle.IsOn;

        var hasChanges =
            !string.Equals(currentLang, _savedSnapshot.Language, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(currentTheme, _savedSnapshot.ThemeMode, StringComparison.OrdinalIgnoreCase) ||
            currentAutoLock != _savedSnapshot.AutoLockMinutes ||
            currentPrivacy != _savedSnapshot.DefaultPrivacyMask ||
            currentAskVault != _savedSnapshot.AskVaultOnStartup;

        if (hasChanges)
        {
            _dirtyStateService.MarkDirty(DirtyKey, () => ViewModel.SaveGeneralSettingsAsync(XamlRoot?.Content as FrameworkElement));
        }
        else
        {
            _dirtyStateService.Clear(DirtyKey);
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
        EvaluateDirtyState();
    }

    private void OnAutoLockChanged(object? sender, decimal newValue)
    {
        if (_isInitializing)
        {
            return;
        }

        ViewModel.AutoLockMinutes = Math.Clamp((int)Math.Round(newValue, MidpointRounding.AwayFromZero), 0, 120);
        EvaluateDirtyState();
    }

    private void OnPrivacyToggled(object sender, RoutedEventArgs e) => EvaluateDirtyState();
    private void OnAskVaultOnStartupToggled(object sender, RoutedEventArgs e) => EvaluateDirtyState();

    private async void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Settings.ResetDefaultsConfirmTitle", "Đặt lại tùy chọn mặc định?"),
            _loc.GetString("Settings.ResetDefaultsConfirmMsg", "Toàn bộ tùy chọn chung sẽ trở về mặc định (Ngôn ngữ: Tiếng Việt, Giao diện: Hệ thống, Tự khóa: 3 phút, Ẩn số tiền: Tắt, Hỏi chọn két: Tắt). Dữ liệu két của bạn vẫn được giữ nguyên."),
            DialogVariant.Standard,
            _loc.GetString("Settings.ResetDefaultsBtn", "Đặt lại mặc định"));

        if (!confirmed)
        {
            return;
        }

        _isInitializing = true;
        try
        {
            ViewModel.SelectedLanguage = "vi";
            ViewModel.SelectedThemeMode = "System";
            ViewModel.AutoLockMinutes = 3;
            ViewModel.DefaultPrivacyMask = false;
            ViewModel.AskVaultOnStartup = false;

            SelectComboByTag(LanguageCombo, "vi");
            SelectComboByTag(ThemeCombo, "System");
            AutoLockBox.Value = 3m;
            PrivacyDefaultToggle.IsOn = false;
            AskVaultOnStartupToggle.IsOn = false;
        }
        finally
        {
            _isInitializing = false;
        }

        if (await ViewModel.SaveGeneralSettingsAsync(XamlRoot?.Content as FrameworkElement))
        {
            CaptureSavedSnapshot();
            _dirtyStateService.Clear(DirtyKey);
        }
    }

    private async void OnSaveGeneralClick(object sender, RoutedEventArgs e)
    {
        if (await ViewModel.SaveGeneralSettingsAsync(XamlRoot?.Content as FrameworkElement))
        {
            CaptureSavedSnapshot();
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

    private async void OnDeleteVaultClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LedgerVault.Application.Interfaces.VaultSummary vault })
        {
            return;
        }

        if (ViewModel.Vaults.Count <= 1 || string.Equals(vault.Id, ViewModel.ActiveVaultId, StringComparison.OrdinalIgnoreCase))
        {
            _toast.ShowWarning(_loc.GetString("Settings.CannotDeleteActiveVault", "Không thể xóa két đang mở hoặc két duy nhất còn lại. Hãy chuyển sang két khác trước."));
            return;
        }

        var lockService = App.Services.GetRequiredService<LedgerVault.Application.Interfaces.IAppLockService>();
        var lockState = await lockService.GetStateAsync(vault.Id);
        var hasPin = lockState.HasPinConfigured;

        var verifyBox = hasPin
            ? (UIElement)new PinCodeInput
            {
                Header = _loc.GetString("Lock.DeleteVaultPinPrompt", "Nhập mã PIN hiện tại của két để xác nhận xóa vĩnh viễn:"),
                IsCompact = true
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
            Text = string.Format(
                _loc.GetString("Settings.DeleteVaultConfirm", "Xóa vĩnh viễn két \"{0}\" và toàn bộ dữ liệu mã hóa bên trong? Thao tác này không thể hoàn tác."),
                vault.Name),
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(verifyBox);
        panel.Children.Add(errText);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Vault.DeleteTitle", "Xóa két?"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Delete", "Xóa vĩnh viễn"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (verifyBox is PinCodeInput pinInput)
        {
            pinInput.PinChanged += (_, pin) => dlg.IsPrimaryButtonEnabled = pin.Length == 6;
        }
        else if (verifyBox is TextBox tb)
        {
            tb.TextChanged += (_, _) => dlg.IsPrimaryButtonEnabled = string.Equals(tb.Text?.Trim(), vault.Name, StringComparison.Ordinal);
        }

        dlg.PrimaryButtonClick += async (_, args) =>
        {
            if (verifyBox is PinCodeInput p)
            {
                var deferral = args.GetDeferral();
                try
                {
                    var verify = await lockService.VerifyPinOnlyAsync(vault.Id, p.Pin);
                    if (!verify.IsSuccess)
                    {
                        errText.Text = _loc.GetString("Error.Crypto.InvalidPin", "Mã PIN không đúng.");
                        errText.Visibility = Visibility.Visible;
                        p.TriggerErrorShake();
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
            await ViewModel.DeleteVaultAsync(vault.Id);
        }
    }

    private async void OnCreateVaultClick(object sender, RoutedEventArgs e)
    {
        await ShowCreateVaultDialogAsync();
    }

    private async Task ShowCreateVaultDialogAsync()
    {
        var nameBox = new TextBox
        {
            Header = _loc.GetString("Vault.NameHeader", "Tên két"),
            PlaceholderText = _loc.GetString("Vault.NamePlaceholder", "Cá nhân, Gia đình, Kinh doanh...")
        };
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("LedgerTextBoxStyle", out var tbStyle) && tbStyle is Style s1)
        {
            nameBox.Style = s1;
        }

        var currCombo = new ComboBox
        {
            Header = _loc.GetString("Vault.CurrencyHeader", "Tiền tệ gốc"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("LedgerComboBoxStyle", out var cbStyle) && cbStyle is Style s2)
        {
            currCombo.Style = s2;
        }
        currCombo.Items.Add("VND");
        currCombo.Items.Add("USD");
        currCombo.SelectedIndex = 0;

        var templateCombo = new ComboBox
        {
            Header = _loc.GetString("Vault.TemplateHeader", "Mẫu khởi tạo"),
            ItemsSource = new[]
            {
                _loc.GetString("Vault.Template.Personal", "Cá nhân mặc định (Tiền mặt + Ngân hàng)"),
                _loc.GetString("Vault.Template.Family", "Gia đình (Tiền mặt + Chung + Quỹ dự phòng)"),
                _loc.GetString("Vault.Template.Empty", "Trống (Tự tạo ví sau)")
            },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (cbStyle is Style s3)
        {
            templateCombo.Style = s3;
        }

        var pinBox = new PinCodeInput
        {
            Header = _loc.GetString("Vault.InitialPinHeader", "Mã PIN 6 số (bắt buộc)"),
            IsCompact = true
        };
        var confirmPinBox = new PinCodeInput
        {
            Header = _loc.GetString("Lock.ConfirmPin", "Nhập lại mã PIN mới"),
            IsCompact = true
        };

        var switchCheck = new CheckBox
        {
            Content = _loc.GetString("Vault.SwitchAfterCreate", "Chuyển sang két mới ngay sau khi tạo"),
            IsChecked = true
        };

        var inlineError = new NoticeStrip { Severity = NoticeSeverity.Error, IsOpen = false };

        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(nameBox);
        panel.Children.Add(currCombo);
        panel.Children.Add(templateCombo);
        panel.Children.Add(pinBox);
        panel.Children.Add(confirmPinBox);
        panel.Children.Add(switchCheck);
        panel.Children.Add(inlineError);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Vault.CreateTitle", "Tạo Vault mới"),
            Content = new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 520
            },
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Xác nhận"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        void UpdateCreateEnabled()
        {
            inlineError.IsOpen = false;
            var validName = !string.IsNullOrWhiteSpace(nameBox.Text);
            var pin = pinBox.Pin;
            var confirm = confirmPinBox.Pin;
            var validPin = pin.Length == 6 && pin.All(char.IsDigit) && string.Equals(pin, confirm, StringComparison.Ordinal);
            confirmPinBox.SetErrorState(confirm.Length == 6 && !string.Equals(pin, confirm, StringComparison.Ordinal));
            dlg.IsPrimaryButtonEnabled = validName && validPin;
        }

        nameBox.TextChanged += (_, _) => UpdateCreateEnabled();
        pinBox.PinChanged += (_, _) => UpdateCreateEnabled();
        confirmPinBox.PinChanged += (_, _) => UpdateCreateEnabled();
        dlg.Opened += (_, _) => nameBox.Focus(FocusState.Programmatic);

        LedgerVault.Application.Interfaces.CreateVaultResult? created = null;
        var selectedCurrency = "VND";
        var selectedTemplate = 0;

        dlg.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                inlineError.IsOpen = false;
                selectedCurrency = currCombo.SelectedItem?.ToString() ?? "VND";
                selectedTemplate = templateCombo.SelectedIndex;

                var createRes = await ViewModel.CreateVaultAsync(nameBox.Text.Trim(), selectedCurrency, pinBox.Pin);
                if (!createRes.IsSuccess || createRes.Value is null)
                {
                    inlineError.Message = createRes.Error is { } err
                        ? _loc.GetErrorMessage(err)
                        : _loc.GetString("Error.Internal.Unexpected", "Không thể tạo két mới.");
                    inlineError.IsOpen = true;
                    args.Cancel = true;
                    return;
                }

                created = createRes.Value;
            }
            finally
            {
                deferral.Complete();
            }
        };

        if (await dlg.ShowAsync() != ContentDialogResult.Primary || created is null)
        {
            return;
        }

        await SeedVaultTemplateAccountsAsync(created.Vault.Id, selectedCurrency, selectedTemplate);
        await ShowRecoveryKeyOnceDialogAsync(created.RecoveryKeyFormatted);

        if (switchCheck.IsChecked == true)
        {
            await ViewModel.SwitchVaultAsync(created.Vault.Id);
        }

        _toast.ShowSuccess(
            _loc.GetString("Settings.VaultCreatedTitle", "Đã tạo két mới thành công"),
            $"{created.Vault.Name} ({created.Vault.BaseCurrency})");
    }

    private async Task SeedVaultTemplateAccountsAsync(string vaultId, string currency, int templateIndex)
    {
        if (templateIndex == 2)
        {
            return;
        }

        var accountService = App.Services.GetRequiredService<LedgerVault.Application.Interfaces.IAccountService>();
        if (templateIndex == 1)
        {
            await accountService.CreateAccountAsync(new LedgerVault.Application.Interfaces.CreateAccountRequest(
                vaultId, _loc.GetString("Vault.Seed.FamilyCash", "Tiền mặt gia đình"),
                LedgerVault.Domain.Enums.AccountType.Asset, LedgerVault.Domain.Enums.AccountSubType.Cash, currency, true, 0));
            await accountService.CreateAccountAsync(new LedgerVault.Application.Interfaces.CreateAccountRequest(
                vaultId, _loc.GetString("Vault.Seed.SharedBank", "Tài khoản chung"),
                LedgerVault.Domain.Enums.AccountType.Asset, LedgerVault.Domain.Enums.AccountSubType.Bank, currency, true, 0));
            await accountService.CreateAccountAsync(new LedgerVault.Application.Interfaces.CreateAccountRequest(
                vaultId, _loc.GetString("Vault.Seed.EmergencyFund", "Quỹ dự phòng"),
                LedgerVault.Domain.Enums.AccountType.Asset, LedgerVault.Domain.Enums.AccountSubType.Savings, currency, true, 0));
        }
        else
        {
            await accountService.CreateAccountAsync(new LedgerVault.Application.Interfaces.CreateAccountRequest(
                vaultId, _loc.GetString("Vault.Seed.Cash", "Tiền mặt"),
                LedgerVault.Domain.Enums.AccountType.Asset, LedgerVault.Domain.Enums.AccountSubType.Cash, currency, true, 0));
            await accountService.CreateAccountAsync(new LedgerVault.Application.Interfaces.CreateAccountRequest(
                vaultId, _loc.GetString("Vault.Seed.MainBank", "Ngân hàng chính"),
                LedgerVault.Domain.Enums.AccountType.Asset, LedgerVault.Domain.Enums.AccountSubType.Bank, currency, true, 0));
        }
    }

    private async Task ShowRecoveryKeyOnceDialogAsync(string recoveryKey)
    {
        var keyBox = new TextBox
        {
            Text = recoveryKey,
            IsReadOnly = true,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap
        };
        var copyBtn = new Button
        {
            Content = _loc.GetString("Vault.CopyRecoveryKey", "Sao chép Recovery Key"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("LedgerButtonStyle", out var btnStyle) && btnStyle is Style bs)
        {
            copyBtn.Style = bs;
        }
        copyBtn.Click += (_, _) =>
        {
            var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
            dp.SetText(recoveryKey);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
            Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
            _toast.ShowSuccess(_loc.GetString("Vault.CopyRecoveryKey", "Đã sao chép Recovery Key"));
        };

        var ackCheck = new CheckBox
        {
            Content = _loc.GetString("Vault.SavedRecoveryConfirm", "Tôi đã lưu Recovery Key ở nơi an toàn ngoài máy tính này.")
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 400 };
        panel.Children.Add(new NoticeStrip
        {
            Severity = NoticeSeverity.Warning,
            IsOpen = true,
            Message = _loc.GetString("Vault.RecoveryOnceNotice", "Recovery Key chỉ hiển thị một lần duy nhất. Bạn cần khóa này để khôi phục Vault khi cài lại Windows hoặc đổi máy.")
        });
        panel.Children.Add(keyBox);
        panel.Children.Add(copyBtn);
        panel.Children.Add(ackCheck);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Vault.RecoveryModalTitle", "Lưu Recovery Key của bạn"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Hoàn tất"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);
        ackCheck.Checked += (_, _) => dlg.IsPrimaryButtonEnabled = true;
        ackCheck.Unchecked += (_, _) => dlg.IsPrimaryButtonEnabled = false;
        await dlg.ShowAsync();
    }

    private void UpdatePinLockUi()
    {
        var enabled = ViewModel.HasPinConfigured;
        PinStatusText.Text = enabled
            ? _loc.GetString("Settings.PinStatusEnabled", "Đang bật")
            : _loc.GetString("Settings.PinStatusDisabled", "Chưa bật");
        SetPinButtonText.Text = enabled
            ? _loc.GetString("Settings.ChangePin", "Đổi mã PIN")
            : _loc.GetString("Settings.EnablePin", "Đặt mã PIN");
        LockNowButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        RemovePinButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;

        var theme = ActualTheme;
        var bgKey = enabled ? "Brush.Badge.EmeraldBg" : "Brush.Skeleton.Base";
        var fgKey = enabled ? "Brush.Accent.Emerald" : "Brush.Text.Secondary";
        if (ThemeService.ResolveBrush(bgKey, theme) is Microsoft.UI.Xaml.Media.Brush bg)
        {
            PinStatusBadge.Background = bg;
        }
        if (ThemeService.ResolveBrush(fgKey, theme) is Microsoft.UI.Xaml.Media.Brush fg)
        {
            PinStatusText.Foreground = fg;
        }
    }

    private async void OnSetOrChangePinClick(object sender, RoutedEventArgs e)
    {
        var hasPin = ViewModel.HasPinConfigured;
        var currentPinBox = new PinCodeInput
        {
            Header = _loc.GetString("Lock.CurrentPin", "Mã PIN hiện tại"),
            IsCompact = true,
            Visibility = hasPin ? Visibility.Visible : Visibility.Collapsed
        };
        var newPinBox = new PinCodeInput
        {
            Header = _loc.GetString("Lock.NewPin", "Mã PIN mới (6 chữ số)"),
            IsCompact = true
        };
        var confirmPinBox = new PinCodeInput
        {
            Header = _loc.GetString("Lock.ConfirmPin", "Nhập lại mã PIN mới"),
            IsCompact = true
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

        var dlg = new ContentDialog
        {
            Title = hasPin
                ? _loc.GetString("Settings.ChangePin", "Đổi mã PIN")
                : _loc.GetString("Settings.EnablePin", "Đặt mã PIN"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        void UpdatePinMismatchHint()
        {
            confirmPinBox.SetErrorState(confirmPinBox.Pin.Length == 6 && !string.Equals(newPinBox.Pin, confirmPinBox.Pin, StringComparison.Ordinal));
        }
        newPinBox.PinChanged += (_, _) => UpdatePinMismatchHint();
        confirmPinBox.PinChanged += (_, _) => UpdatePinMismatchHint();

        dlg.PrimaryButtonClick += (_, args) =>
        {
            var newPin = newPinBox.Pin;
            var confirmPin = confirmPinBox.Pin;
            if (hasPin && string.IsNullOrWhiteSpace(currentPinBox.Pin))
            {
                validationText.Text = _loc.GetString("Lock.CurrentPinRequired", "Vui lòng nhập mã PIN hiện tại.");
                validationText.Visibility = Visibility.Visible;
                currentPinBox.TriggerErrorShake();
                args.Cancel = true;
                return;
            }
            if (newPin.Length != 6 || !newPin.All(char.IsDigit))
            {
                validationText.Text = _loc.GetString("Lock.PinMustBe6Digits", "Mã PIN phải gồm đúng 6 chữ số (0-9).");
                validationText.Visibility = Visibility.Visible;
                newPinBox.TriggerErrorShake();
                args.Cancel = true;
                return;
            }
            if (!string.Equals(newPin, confirmPin, StringComparison.Ordinal))
            {
                validationText.Text = _loc.GetString("Lock.PinMismatch", "Mã PIN xác nhận không khớp.");
                validationText.Visibility = Visibility.Visible;
                confirmPinBox.TriggerErrorShake();
                args.Cancel = true;
                return;
            }
            validationText.Visibility = Visibility.Collapsed;
        };

        dlg.Opened += (_, _) => (hasPin ? currentPinBox : newPinBox).FocusInput();

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.SetOrChangePinAsync(newPinBox.Pin, hasPin ? currentPinBox.Pin : null);
        }
    }

    private async void OnRemovePinClick(object sender, RoutedEventArgs e)
    {
        var currentPinBox = new PinCodeInput
        {
            Header = _loc.GetString("Lock.CurrentPin", "Mã PIN hiện tại"),
            IsCompact = true
        };
        var notice = new TextBlock
        {
            Text = _loc.GetString("Settings.RemovePinConfirm", "Nhập mã PIN hiện tại để tắt khóa ứng dụng. Dữ liệu két vẫn được mã hóa AES-256 trên thiết bị."),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap
        };
        if (ThemeService.ResolveBrush("Brush.Text.Secondary", ActualTheme) is Microsoft.UI.Xaml.Media.Brush secBrush)
        {
            notice.Foreground = secBrush;
        }

        var errText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        if (ThemeService.ResolveBrush("Brush.Status.Expense", ActualTheme) is Microsoft.UI.Xaml.Media.Brush errBrush)
        {
            errText.Foreground = errBrush;
        }

        var panel = new StackPanel { Spacing = 12, MinWidth = 340 };
        panel.Children.Add(notice);
        panel.Children.Add(currentPinBox);
        panel.Children.Add(errText);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Settings.RemovePin", "Tắt mã PIN"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Xác nhận"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        currentPinBox.PinChanged += (_, pin) =>
        {
            if (errText.Visibility == Visibility.Visible && pin.Length > 0)
            {
                errText.Visibility = Visibility.Collapsed;
            }
            dlg.IsPrimaryButtonEnabled = pin.Length == 6;
        };

        dlg.Opened += (_, _) => currentPinBox.FocusInput();

        dlg.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var removed = await ViewModel.RemovePinAsync(currentPinBox.Pin);
                if (!removed)
                {
                    errText.Text = string.IsNullOrWhiteSpace(ViewModel.ErrorMessage)
                        ? _loc.GetString("Error.Crypto.InvalidPin", "Mã PIN không chính xác.")
                        : ViewModel.ErrorMessage;
                    errText.Visibility = Visibility.Visible;
                    currentPinBox.Clear();
                    currentPinBox.TriggerErrorShake();
                    currentPinBox.FocusInput();
                    args.Cancel = true;
                }
            }
            finally
            {
                deferral.Complete();
            }
        };

        await dlg.ShowAsync();
    }

    private async void OnLockNowClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.LockNowAsync();
        MainWindow.CurrentInstance?.NavigateToTag("lock");
    }

    private async void OnCreateBackupClick(object sender, RoutedEventArgs e)
    {
        var pwBox = new VaultPasswordBox
        {
            Header = _loc.GetString("Settings.BackupPasswordPrompt", "Mật khẩu sao lưu (tối thiểu 10 ký tự)"),
            LeadingGlyph = "\uE8D7",
            MinLength = 10,
            ShowStrengthMeter = true
        };
        var confirmPwBox = new VaultPasswordBox
        {
            Header = _loc.GetString("Settings.BackupConfirmPassword", "Xác nhận mật khẩu sao lưu"),
            LeadingGlyph = "\uE72E"
        };
        var destBox = new TextBox
        {
            Header = _loc.GetString("Settings.BackupChooseLocation", "Đường dẫn lưu (để trống = thư mục mặc định)"),
            PlaceholderText = $"LedgerVault_{ViewModel.ActiveVaultId}.lvbackup"
        };
        var browseBtn = new Button
        {
            Content = _loc.GetString("Import.BrowseFile", "Chọn nơi lưu"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        browseBtn.Click += async (_, _) =>
        {
            if (MainWindow.CurrentInstance is null) return;
            var picker = new Windows.Storage.Pickers.FileSavePicker();
            picker.SuggestedFileName = $"LedgerVault_{ViewModel.ActiveVaultId}_{DateTimeOffset.Now:yyyyMMdd_HHmm}";
            picker.FileTypeChoices.Add("LedgerVault Backup", [".lvbackup"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.CurrentInstance));
            var file = await picker.PickSaveFileAsync();
            if (file is not null) destBox.Text = file.Path;
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(pwBox);
        panel.Children.Add(confirmPwBox);
        panel.Children.Add(destBox);
        panel.Children.Add(browseBtn);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Settings.CreateBackupBtn", "Tạo .lvbackup"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Tạo"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        void Validate()
        {
            var pw = pwBox.Password;
            var confirm = confirmPwBox.Password;
            confirmPwBox.SetMatchState(confirm.Length == 0 ? null : string.Equals(pw, confirm, StringComparison.Ordinal));
            dlg.IsPrimaryButtonEnabled =
                pw.Length >= 10
                && string.Equals(pw, confirm, StringComparison.Ordinal);
        }
        pwBox.PasswordChanged += (_, _) => Validate();
        confirmPwBox.PasswordChanged += (_, _) => Validate();

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.CreateBackupAsync(pwBox.Password, string.IsNullOrWhiteSpace(destBox.Text) ? null : destBox.Text.Trim());
        }
    }

    private async void OnRestoreBackupClick(object sender, RoutedEventArgs e) => await ShowRestoreDialogAsync(null);

    private async void OnRestoreListedBackupClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            await ShowRestoreDialogAsync(path);
        }
    }

    private async void OnDeleteBackupClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LedgerVault.Application.Interfaces.BackupFileInfo backup }) return;

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Common.Delete", "Xóa"),
            backup.FileName,
            DialogVariant.Danger);
        if (ok)
        {
            await ViewModel.DeleteBackupAsync(backup);
        }
    }

    private async Task ShowRestoreDialogAsync(string? initialPath)
    {
        var pathBox = new TextBox
        {
            Header = _loc.GetString("Settings.BackupPathField", "Backup File Path (.lvbackup)"),
            Text = initialPath ?? string.Empty
        };
        var browseBtn = new Button
        {
            Content = _loc.GetString("Import.BrowseFile", "Chọn file"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        browseBtn.Click += async (_, _) =>
        {
            if (MainWindow.CurrentInstance is null) return;
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(".lvbackup");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.CurrentInstance));
            var file = await picker.PickSingleFileAsync();
            if (file is not null) pathBox.Text = file.Path;
        };

        var pwBox = new VaultPasswordBox
        {
            Header = _loc.GetString("Settings.BackupPasswordPrompt", "Mật khẩu sao lưu (tối thiểu 10 ký tự)"),
            LeadingGlyph = "\uE72E",
            MinLength = 10
        };
        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(pathBox);
        panel.Children.Add(browseBtn);
        panel.Children.Add(pwBox);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Settings.RestoreBackupBtn", "Khôi phục .lvbackup"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Khôi phục"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        void Validate()
        {
            dlg.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(pathBox.Text) && pwBox.Password.Length >= 10;
        }
        pathBox.TextChanged += (_, _) => Validate();
        pwBox.PasswordChanged += (_, _) => Validate();
        Validate();

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(pathBox.Text))
        {
            await ViewModel.RestoreBackupAsync(pathBox.Text.Trim(), pwBox.Password);
        }
    }

    private async void OnExportCsvClick(object sender, RoutedEventArgs e) => await ViewModel.ExportCsvAsync();
    private async void OnExportExcelClick(object sender, RoutedEventArgs e) => await ViewModel.ExportExcelAsync();
    private async void OnExportPdfClick(object sender, RoutedEventArgs e) => await ViewModel.ExportPdfAsync();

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
