using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Models;
using Microsoft.Extensions.Logging;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly ISettingsService _settingsService;
    private readonly IVaultService _vaultService;
    private readonly ILogger<DashboardViewModel> _logger;

    public DashboardViewModel(
        IDatabaseBootstrapper bootstrapper,
        ISettingsService settingsService,
        IVaultService vaultService,
        ILogger<DashboardViewModel> logger)
    {
        _bootstrapper = bootstrapper;
        _settingsService = settingsService;
        _vaultService = vaultService;
        _logger = logger;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
    }

    private void OnActiveVaultChanged(object? sender, string vaultId)
    {
        _ = InitializeAsync();
    }

    private string ResolveVaultId() =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial StartupDiagnostics? Diagnostics { get; set; }

    [ObservableProperty]
    public partial string IntegrityStatus { get; set; } = "Pending";

    [ObservableProperty]
    public partial string EncryptionBadgeText { get; set; } = "Checking...";

    [ObservableProperty]
    public partial string SchemaVersionText { get; set; } = "v-";

    [ObservableProperty]
    public partial string JournalModeText { get; set; } = "-";

    [ObservableProperty]
    public partial string SeedSummaryText { get; set; } = "-";

    [ObservableProperty]
    public partial string DatabaseSizeText { get; set; } = "-";

    [ObservableProperty]
    public partial string CorrelationIdText { get; set; } = "-";

    [ObservableProperty]
    public partial string LogsDirectoryText { get; set; } = "-";

    [ObservableProperty]
    public partial string DatabasePathText { get; set; } = "-";

    [ObservableProperty]
    public partial string CurrentLanguage { get; set; } = "vi";

    [ObservableProperty]
    public partial bool SettingsRecovered { get; set; }

    [RelayCommand]
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        HasError = false;
        ErrorMessage = null;

        try
        {
            var result = await _bootstrapper.BootstrapAsync(ResolveVaultId(), ct);
            if (!result.IsSuccess || result.Value is null)
            {
                ErrorMessage = result.Error is { } err ? $"{err.Code} ({err.I18nKey})" : "Bootstrap failed.";
                HasError = true;
                return;
            }

            var d = result.Value;
            Diagnostics = d;
            EncryptionBadgeText = d.IsSqlCipherEncrypted ? "AES-256 SQLCipher" : "Unencrypted";
            SchemaVersionText = $"v{d.SchemaVersion} (+{d.AppliedMigrationsCount})";
            JournalModeText = d.JournalMode.ToUpperInvariant();
            SeedSummaryText = $"{d.SeededCategoriesCount} categories / {d.SeededScenariosCount} baseline";
            DatabaseSizeText = $"{d.DatabaseSizeBytes:N0} B";
            CorrelationIdText = d.CorrelationId;
            LogsDirectoryText = d.LogsDirectory;
            DatabasePathText = d.DatabasePath;
            SettingsRecovered = d.SettingsRecoveredFromCorruption;
            CurrentLanguage = _settingsService.Current.Language;
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error initializing dashboard diagnostics.");
            ErrorMessage = "INTERNAL_UNEXPECTED";
            HasError = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task RunIntegrityCheckAsync(CancellationToken ct = default)
    {
        IntegrityStatus = "Checking...";
        var result = await _bootstrapper.RunIntegrityCheckAsync(ResolveVaultId(), ct);
        IntegrityStatus = result.IsSuccess ? (result.Value ?? "unknown").ToUpperInvariant() : (result.Error?.Code ?? "FAILED");
    }

    public async Task ToggleLanguageAsync()
    {
        var next = string.Equals(_settingsService.Current.Language, "vi", StringComparison.OrdinalIgnoreCase) ? "en" : "vi";
        var updated = _settingsService.Current with { Language = next };
        await _settingsService.SaveAsync(updated);
        CurrentLanguage = next;
    }

    public void Dispose()
    {
        _vaultService.ActiveVaultChanged -= OnActiveVaultChanged;
    }
}
