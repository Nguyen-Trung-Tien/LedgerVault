using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly IVaultService _vaultService;
    private readonly IAppLockService _appLockService;
    private readonly IKeyStore _keyStore;
    private readonly IVaultCryptoService _vaultCryptoService;
    private readonly IBackupRestoreService _backupRestoreService;
    private readonly IAuditLogService _auditLogService;
    private readonly IAppPaths _appPaths;
    private readonly LocalizationService _loc;
    private readonly ThemeService _themeService;
    private readonly PrivacyMaskService _privacyMask;

    private readonly List<BackupFileInfo> _allBackups = [];
    private readonly List<AuditLog> _allAudits = [];

    public BatchObservableCollection<VaultSummary> Vaults { get; } = [];
    public BatchObservableCollection<AuditLog> RecentAudits { get; } = [];
    public BatchObservableCollection<BackupFileInfo> Backups { get; } = [];

    [ObservableProperty] public partial int BackupsCurrentPage { get; set; } = 1;
    [ObservableProperty] public partial int BackupsPageSize { get; set; } = 10;
    [ObservableProperty] public partial int TotalBackupsCount { get; set; }

    [ObservableProperty] public partial int AuditsCurrentPage { get; set; } = 1;
    [ObservableProperty] public partial int AuditsPageSize { get; set; } = 10;
    [ObservableProperty] public partial int TotalAuditsCount { get; set; }

    [ObservableProperty] public partial string SelectedLanguage { get; set; } = "vi";
    [ObservableProperty] public partial string SelectedThemeMode { get; set; } = "System";
    [ObservableProperty] public partial int AutoLockMinutes { get; set; } = 5;
    [ObservableProperty] public partial bool DefaultPrivacyMask { get; set; }
    [ObservableProperty] public partial bool AskVaultOnStartup { get; set; }
    [ObservableProperty] public partial string ActiveVaultId { get; set; } = "default";
    [ObservableProperty] public partial string DataDirectoryPath { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPinConfigured { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasStatusMessage { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }

    public SettingsViewModel(
        ISettingsService settingsService,
        IVaultService vaultService,
        IAppLockService appLockService,
        IKeyStore keyStore,
        IVaultCryptoService vaultCryptoService,
        IBackupRestoreService backupRestoreService,
        IAuditLogService auditLogService,
        IAppPaths appPaths,
        LocalizationService loc,
        ThemeService themeService,
        PrivacyMaskService privacyMask)
    {
        _settingsService = settingsService;
        _vaultService = vaultService;
        _appLockService = appLockService;
        _keyStore = keyStore;
        _vaultCryptoService = vaultCryptoService;
        _backupRestoreService = backupRestoreService;
        _auditLogService = auditLogService;
        _appPaths = appPaths;
        _loc = loc;
        _themeService = themeService;
        _privacyMask = privacyMask;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        HasError = false;
        try
        {
            var cfg = _settingsService.Current;
            SelectedLanguage = cfg.Language;
            SelectedThemeMode = cfg.ThemeMode;
            AutoLockMinutes = cfg.AutoLockMinutes;
            DefaultPrivacyMask = cfg.PrivacyMaskEnabled;
            AskVaultOnStartup = cfg.AskVaultOnStartup;
            ActiveVaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            DataDirectoryPath = _appPaths.BaseDirectory;

            var vaultsRes = await _vaultService.ListVaultsAsync();
            if (vaultsRes.IsSuccess && vaultsRes.Value is not null)
            {
                Vaults.ReplaceAll(vaultsRes.Value);
            }
            else
            {
                Vaults.Clear();
            }

            var lockState = await _appLockService.GetStateAsync(ActiveVaultId);
            HasPinConfigured = lockState.HasPinConfigured;

            var auditsRes = await _auditLogService.GetRecentAsync(ActiveVaultId, 100);
            _allAudits.Clear();
            if (auditsRes.IsSuccess && auditsRes.Value is not null)
            {
                _allAudits.AddRange(auditsRes.Value);
            }
            TotalAuditsCount = _allAudits.Count;
            RefreshAuditsPage();

            var backupsRes = await _backupRestoreService.ListBackupsAsync(ActiveVaultId);
            _allBackups.Clear();
            if (backupsRes.IsSuccess && backupsRes.Value is not null)
            {
                _allBackups.AddRange(backupsRes.Value);
            }
            TotalBackupsCount = _allBackups.Count;
            RefreshBackupsPage();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SetBackupsPage(int page)
    {
        BackupsCurrentPage = Math.Max(1, page);
        RefreshBackupsPage();
    }

    public void SetBackupsPageSize(int pageSize)
    {
        BackupsPageSize = Math.Max(1, pageSize);
        BackupsCurrentPage = 1;
        RefreshBackupsPage();
    }

    public void SetAuditsPage(int page)
    {
        AuditsCurrentPage = Math.Max(1, page);
        RefreshAuditsPage();
    }

    public void SetAuditsPageSize(int pageSize)
    {
        AuditsPageSize = Math.Max(1, pageSize);
        AuditsCurrentPage = 1;
        RefreshAuditsPage();
    }

    private void RefreshBackupsPage()
    {
        var pageItems = PaginationBar.Slice(_allBackups, BackupsCurrentPage, BackupsPageSize, out var clampedPage, out _);
        BackupsCurrentPage = clampedPage;
        Backups.ReplaceAll(pageItems);
    }

    private void RefreshAuditsPage()
    {
        var pageItems = PaginationBar.Slice(_allAudits, AuditsCurrentPage, AuditsPageSize, out var clampedPage, out _);
        AuditsCurrentPage = clampedPage;
        RecentAudits.ReplaceAll(pageItems);
    }

    public async Task<bool> SaveGeneralSettingsAsync(Microsoft.UI.Xaml.FrameworkElement? themeRoot)
    {
        HasError = false;
        var updated = _settingsService.Current with
        {
            Language = SelectedLanguage,
            ThemeMode = SelectedThemeMode,
            AutoLockMinutes = Math.Clamp(AutoLockMinutes, 0, 120),
            PrivacyMaskEnabled = DefaultPrivacyMask,
            AskVaultOnStartup = AskVaultOnStartup
        };

        var res = await _settingsService.SaveAsync(updated);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Failed to save settings.";
            HasError = true;
            return false;
        }

        _loc.SetLanguage(SelectedLanguage);
        _privacyMask.SetMasked(DefaultPrivacyMask);
        if (themeRoot is not null)
        {
            _themeService.ApplyTheme(themeRoot, SelectedThemeMode);
        }

        StatusMessage = _loc.GetString("Settings.SavedSuccess", "Settings saved.");
        HasStatusMessage = true;
        return true;
    }

    public async Task<string?> RotateRecoveryKeyAsync()
    {
        HasError = false;
        var keyRes = await _keyStore.GetOrCreateVaultKeyAsync(ActiveVaultId);
        if (!keyRes.IsSuccess || keyRes.Value is null)
        {
            ErrorMessage = keyRes.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Key unavailable.";
            HasError = true;
            return null;
        }

        var rotRes = await _vaultCryptoService.RotateRecoveryKeyAsync(ActiveVaultId, keyRes.Value);
        if (!rotRes.IsSuccess || rotRes.Value is null)
        {
            ErrorMessage = rotRes.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Rotation failed.";
            HasError = true;
            return null;
        }

        StatusMessage = _loc.GetString("Settings.RecoveryRotated", "Recovery key rotated successfully. Store it offline.");
        HasStatusMessage = true;
        return rotRes.Value.RecoveryKeyFormatted;
    }

    public async Task<bool> SwitchVaultAsync(string vaultId)
    {
        var res = await _vaultService.SwitchVaultAsync(vaultId);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Switch failed.";
            HasError = true;
            return false;
        }

        ActiveVaultId = vaultId;
        await LoadAsync();
        StatusMessage = _loc.GetString("Settings.VaultSwitched", "Active vault switched.");
        HasStatusMessage = true;
        return true;
    }

    public async Task<bool> DeleteVaultAsync(string vaultId)
    {
        HasError = false;
        if (Vaults.Count <= 1 || string.Equals(vaultId, ActiveVaultId, StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = _loc.GetString("Settings.CannotDeleteActiveVault", "Không thể xóa két đang mở hoặc két duy nhất còn lại. Hãy chuyển sang két khác trước.");
            HasError = true;
            return false;
        }

        var res = await _vaultService.DeleteVaultAsync(vaultId);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Delete failed.";
            HasError = true;
            return false;
        }

        await LoadAsync();
        StatusMessage = _loc.GetString("Settings.VaultDeleted", "Đã xóa két thành công.");
        HasStatusMessage = true;
        return true;
    }

    public async Task<Result<CreateVaultResult>> CreateVaultAsync(string name, string currency, string? initialPin = null)
    {
        var res = await _vaultService.CreateVaultAsync(new CreateVaultRequest(name, currency, initialPin));
        if (!res.IsSuccess || res.Value is null)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : _loc.GetString("Error.Internal.Unexpected", "Vault creation failed.");
            return res;
        }

        await LoadAsync();
        return res;
    }

    public async Task<bool> CreateBackupAsync(string password, string? customDestinationPath = null)
    {
        var path = customDestinationPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            var backupsDir = _appPaths.GetVaultBackupsDirectory(ActiveVaultId);
            Directory.CreateDirectory(backupsDir);
            path = Path.Combine(backupsDir, $"LedgerVault_{ActiveVaultId}_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.lvbackup");
        }

        var res = await _backupRestoreService.CreateEncryptedBackupAsync(ActiveVaultId, path, password);
        if (!res.IsSuccess || res.Value is null)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Backup failed.";
            HasError = true;
            return false;
        }

        StatusMessage = $"{_loc.GetString("Settings.BackupCreated", "Encrypted backup created")}: {res.Value.BackupFilePath}";
        HasStatusMessage = true;
        await LoadAsync();
        return true;
    }

    public async Task<bool> DeleteBackupAsync(BackupFileInfo backup)
    {
        var res = await _backupRestoreService.DeleteBackupAsync(ActiveVaultId, backup.FilePath);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Delete failed.";
            HasError = true;
            return false;
        }

        StatusMessage = _loc.GetString("Settings.BackupDeleted", "Đã xóa bản sao lưu.");
        HasStatusMessage = true;
        await LoadAsync();
        return true;
    }

    public async Task<bool> RestoreBackupAsync(string sourcePath, string password)
    {
        var res = await _backupRestoreService.RestoreEncryptedBackupAsync(ActiveVaultId, sourcePath, password);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Restore failed.";
            HasError = true;
            return false;
        }

        StatusMessage = _loc.GetString("Settings.BackupRestored", "Vault restored from encrypted backup.");
        HasStatusMessage = true;
        // Trigger ActiveVaultChanged so MainWindow clears cached pages & all screens reload the restored DB
        _ = await _vaultService.SwitchVaultAsync(ActiveVaultId);
        await LoadAsync();
        return true;
    }

    public async Task<bool> SetOrChangePinAsync(string newPin, string? currentPin)
    {
        HasError = false;
        var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? ActiveVaultId : _vaultService.ActiveVaultId;
        ActiveVaultId = vaultId;
        var res = await _appLockService.SetPinAsync(vaultId, newPin, currentPin);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : _loc.GetString("Lock.InvalidPin", "Mã PIN không hợp lệ.");
            HasError = true;
            return false;
        }

        HasPinConfigured = true;
        StatusMessage = _loc.GetString("Lock.PinSaved", "Đã lưu mã PIN khóa ứng dụng.");
        HasStatusMessage = true;
        await LoadAsync();
        return true;
    }

    public async Task<bool> RemovePinAsync(string currentPin)
    {
        HasError = false;
        var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? ActiveVaultId : _vaultService.ActiveVaultId;
        ActiveVaultId = vaultId;
        var res = await _appLockService.RemovePinAsync(vaultId, currentPin);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : _loc.GetString("Lock.InvalidPin", "Mã PIN hiện tại không đúng.");
            HasError = true;
            return false;
        }

        HasPinConfigured = false;
        StatusMessage = _loc.GetString("Lock.PinRemoved", "Đã tắt khóa ứng dụng bằng mã PIN.");
        HasStatusMessage = true;
        await LoadAsync();
        return true;
    }

    public async Task LockNowAsync()
    {
        if (!HasPinConfigured)
        {
            return;
        }

        await _appLockService.LockAsync(ActiveVaultId);
    }

    public async Task<bool> ExportCsvAsync()
    {
        var backupsDir = _appPaths.GetVaultBackupsDirectory(ActiveVaultId);
        Directory.CreateDirectory(backupsDir);
        var path = Path.Combine(backupsDir, $"LedgerVault_{ActiveVaultId}_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.csv");
        var res = await _backupRestoreService.ExportLedgerCsvAsync(ActiveVaultId, path);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Export failed.";
            HasError = true;
            return false;
        }

        StatusMessage = $"{_loc.GetString("Settings.CsvExported", "CSV exported")}: {res.Value}";
        HasStatusMessage = true;
        return true;
    }

    public async Task<bool> ExportExcelAsync()
    {
        var backupsDir = _appPaths.GetVaultBackupsDirectory(ActiveVaultId);
        Directory.CreateDirectory(backupsDir);
        var path = Path.Combine(backupsDir, $"LedgerVault_{ActiveVaultId}_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.xlsx");
        var res = await _backupRestoreService.ExportLedgerExcelAsync(ActiveVaultId, path);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Export failed.";
            HasError = true;
            return false;
        }

        StatusMessage = $"{_loc.GetString("Settings.ExcelExported", "Excel exported")}: {res.Value}";
        HasStatusMessage = true;
        return true;
    }

    public async Task<bool> ExportPdfAsync()
    {
        var backupsDir = _appPaths.GetVaultBackupsDirectory(ActiveVaultId);
        Directory.CreateDirectory(backupsDir);
        var path = Path.Combine(backupsDir, $"LedgerVault_{ActiveVaultId}_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.pdf");
        var res = await _backupRestoreService.ExportLedgerPdfAsync(ActiveVaultId, path);
        if (!res.IsSuccess)
        {
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e.I18nKey, e.Code) : "Export failed.";
            HasError = true;
            return false;
        }

        StatusMessage = $"{_loc.GetString("Settings.PdfExported", "PDF exported")}: {res.Value}";
        HasStatusMessage = true;
        return true;
    }
}
