using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Models;
using Microsoft.Extensions.Logging;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed partial class DashboardViewModel(
    IDatabaseBootstrapper bootstrapper,
    ISettingsService settingsService,
    ILogger<DashboardViewModel> logger) : ObservableObject
{
    public const string DefaultVaultId = "default";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private StartupDiagnostics? _diagnostics;

    [ObservableProperty]
    private string _integrityStatus = "Pending";

    [ObservableProperty]
    private string _encryptionBadgeText = "Checking...";

    [ObservableProperty]
    private string _schemaVersionText = "v-";

    [ObservableProperty]
    private string _journalModeText = "-";

    [ObservableProperty]
    private string _seedSummaryText = "-";

    [ObservableProperty]
    private string _databaseSizeText = "-";

    [ObservableProperty]
    private string _correlationIdText = "-";

    [ObservableProperty]
    private string _logsDirectoryText = "-";

    [ObservableProperty]
    private string _databasePathText = "-";

    [ObservableProperty]
    private string _currentLanguage = "vi";

    [ObservableProperty]
    private bool _settingsRecovered;

    [RelayCommand]
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = null;

        try
        {
            var result = await bootstrapper.BootstrapAsync(DefaultVaultId, ct);
            if (!result.IsSuccess || result.Value is null)
            {
                ErrorMessage = result.Error is { } err ? $"{err.Code} ({err.I18nKey})" : "Bootstrap failed.";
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
            CurrentLanguage = settingsService.Current.Language;
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error initializing dashboard diagnostics.");
            ErrorMessage = "INTERNAL_UNEXPECTED";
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
        var result = await bootstrapper.RunIntegrityCheckAsync(DefaultVaultId, ct);
        IntegrityStatus = result.IsSuccess ? (result.Value ?? "unknown").ToUpperInvariant() : (result.Error?.Code ?? "FAILED");
    }

    public async Task ToggleLanguageAsync()
    {
        var next = string.Equals(settingsService.Current.Language, "vi", StringComparison.OrdinalIgnoreCase) ? "en" : "vi";
        var updated = settingsService.Current with { Language = next };
        await settingsService.SaveAsync(updated);
        CurrentLanguage = next;
    }
}
