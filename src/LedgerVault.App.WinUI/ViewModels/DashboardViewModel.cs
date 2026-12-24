using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Charts;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Models;
using Microsoft.Extensions.Logging;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly IFinancialHealthService _financialHealthService;
    private readonly ISettingsService _settingsService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;
    private readonly ILogger<DashboardViewModel> _logger;
    private CancellationTokenSource? _cts;
    private bool _hasLoadedOnce;
    private bool _disposed;

    [ObservableProperty] public partial IReadOnlyList<ActionRailItem> ActionItems { get; set; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool SettingsRecovered { get; set; }
    [ObservableProperty] public partial bool HasPartialHistoryNotice { get; set; }
    [ObservableProperty] public partial string PartialHistoryText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasActionItems { get; set; }

    // Financial Health KPIs
    [ObservableProperty] public partial string NetWorthText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string AssetsSummaryText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string LiabilitiesSummaryText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string MonthlyIncomeText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string MonthlyExpenseText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string RunwayText { get; set; } = "0.0";
    [ObservableProperty] public partial double RunwayProgress { get; set; }
    [ObservableProperty] public partial string SavingsRateText { get; set; } = "0.0%";
    [ObservableProperty] public partial double SavingsRateProgress { get; set; }
    [ObservableProperty] public partial string DtiText { get; set; } = "0.0%";
    [ObservableProperty] public partial double DtiProgress { get; set; }

    // Native Vector Chart Series
    [ObservableProperty] public partial IReadOnlyList<decimal> NetWorthSparkline { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<CashflowChartPoint> CashflowPoints { get; set; } = [];

    // System Health Compact Summary
    [ObservableProperty] public partial StartupDiagnostics? Diagnostics { get; set; }
    [ObservableProperty] public partial string EncryptionBadgeText { get; set; } = "AES-256";
    [ObservableProperty] public partial string IntegrityStatus { get; set; } = "OK";
    [ObservableProperty] public partial string CurrentLanguage { get; set; } = "vi";

    public DashboardViewModel(
        IDatabaseBootstrapper bootstrapper,
        IFinancialHealthService financialHealthService,
        ISettingsService settingsService,
        IVaultService vaultService,
        LocalizationService loc,
        PrivacyMaskService privacyMask,
        ILogger<DashboardViewModel> logger)
    {
        _bootstrapper = bootstrapper;
        _financialHealthService = financialHealthService;
        _settingsService = settingsService;
        _vaultService = vaultService;
        _loc = loc;
        _privacyMask = privacyMask;
        _logger = logger;

        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
        _loc.LanguageChanged += OnExternalRefreshTrigger;
        _privacyMask.MaskChanged += OnMaskChanged;
    }

    private string ResolveVaultId() =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    private void OnActiveVaultChanged(object? sender, string vaultId)
    {
        _hasLoadedOnce = false;
        TriggerReload();
    }

    private void OnExternalRefreshTrigger(object? sender, string value) => TriggerReload();
    private void OnMaskChanged(object? sender, bool isMasked) => TriggerReload();

    private void TriggerReload()
    {
        if (!_disposed)
        {
            _ = InitializeAsync();
        }
    }

    [RelayCommand]
    public async Task InitializeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        if (!_hasLoadedOnce)
        {
            IsLoading = true;
        }
        HasError = false;
        ErrorCode = string.Empty;
        ErrorMessage = string.Empty;

        try
        {
            var vaultId = ResolveVaultId();
            var bootResult = await _bootstrapper.BootstrapAsync(vaultId, ct);
            if (!bootResult.IsSuccess || bootResult.Value is null)
            {
                ErrorCode = bootResult.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = bootResult.Error is { } err ? _loc.GetErrorMessage(err.I18nKey, err.Code) : "Bootstrap failed.";
                HasError = true;
                return;
            }

            var d = bootResult.Value;
            Diagnostics = d;
            EncryptionBadgeText = d.IsSqlCipherEncrypted
                ? "AES-256 SQLCipher"
                : _loc.GetString("Dashboard.Encryption.Unencrypted", "Chưa mã hóa");
            SettingsRecovered = d.SettingsRecoveredFromCorruption;
            CurrentLanguage = _loc.CurrentLanguage;

            var healthRes = await _financialHealthService.GetSnapshotAsync(vaultId, months: 6, ct);
            if (!healthRes.IsSuccess || healthRes.Value is null)
            {
                ErrorCode = healthRes.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = healthRes.Error is { } err ? _loc.GetErrorMessage(err.I18nKey, err.Code) : "Failed to load financial health.";
                HasError = true;
                return;
            }

            var h = healthRes.Value;
            var masked = _privacyMask.IsMasked;
            var lang = _loc.CurrentLanguage;

            string Fmt(long minor) => LocaleFormatter.FormatMoney(minor, h.BaseCurrency, lang, masked);

            NetWorthText = Fmt(h.NetWorthMinor);
            AssetsSummaryText = Fmt(h.TotalAssetsMinor);
            LiabilitiesSummaryText = Fmt(h.TotalLiabilitiesMinor);
            MonthlyIncomeText = Fmt(h.MonthlyIncomeMinor);
            MonthlyExpenseText = Fmt(h.MonthlyExpenseMinor);

            var monthsUnit = _loc.GetString("Dashboard.MonthsUnit", "months");
            RunwayText = masked ? "•••" : $"{h.RunwayMonths:0.0} {monthsUnit}";
            RunwayProgress = Math.Clamp((double)(h.RunwayMonths / 12m * 100m), 0, 100);

            SavingsRateText = masked
                ? "•••"
                : (h.MonthlyIncomeMinor == 0 ? "N/A" : $"{h.SavingsRatePercent:0.0}%");
            SavingsRateProgress = h.MonthlyIncomeMinor == 0 ? 0 : Math.Clamp((double)h.SavingsRatePercent, 0, 100);

            DtiText = masked ? "•••" : $"{h.DebtToIncomePercent:0.0}%";
            DtiProgress = Math.Clamp((double)h.DebtToIncomePercent, 0, 100);

            HasPartialHistoryNotice = !h.HasSufficientHistory;
            PartialHistoryText = _loc.GetString(
                "Dashboard.PartialHistoryNotice",
                "Less than 3 months of transaction history available. Emergency Runway will become more accurate as you record more months.");

            var divisor = h.BaseCurrencyExponent == 2 ? 100m : 1m;
            NetWorthSparkline = h.MonthlySeries.Select(m => m.CumulativeNetWorthMinor / divisor).ToList();
            CashflowPoints = h.MonthlySeries.Select(m => new CashflowChartPoint(
                Label: m.MonthKey.Length >= 7 ? m.MonthKey[5..7] + "/" + m.MonthKey[2..4] : m.MonthKey,
                Income: m.IncomeMinor / divisor,
                Expense: m.ExpenseMinor / divisor,
                TooltipText: $"{m.MonthKey} — +{(masked ? "•••" : Fmt(m.IncomeMinor))} / -{(masked ? "•••" : Fmt(m.ExpenseMinor))}")).ToList();

            var nextActionItems = h.ActionItems.ToList();
            ActionItems = nextActionItems;
            HasActionItems = nextActionItems.Count > 0;
            _hasLoadedOnce = true;
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Dashboard initialization failed.");
            ErrorCode = "INTERNAL_UNEXPECTED";
            ErrorMessage = _loc.GetErrorMessage("Error.Internal.Unexpected", "Unexpected error.");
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
        var result = await _bootstrapper.RunIntegrityCheckAsync(ResolveVaultId(), ct);
        IntegrityStatus = result.IsSuccess ? (result.Value ?? "ok") : (result.Error?.Code ?? "FAILED");
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _vaultService.ActiveVaultChanged -= OnActiveVaultChanged;
            _loc.LanguageChanged -= OnExternalRefreshTrigger;
            _privacyMask.MaskChanged -= OnMaskChanged;
            _cts?.Cancel();
            _cts?.Dispose();
        }
    }
}
