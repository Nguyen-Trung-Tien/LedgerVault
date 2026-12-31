using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Charts;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record ForecastItemToggle(
    string Id,
    string Name,
    string KindLabel,
    string AmountText,
    string ScheduleText,
    bool IsEnabled);

public sealed record ForecastMonthDisplay(
    string MonthKey,
    string IncomeText,
    string ExpenseText,
    string WhatIfText,
    string EndingBalanceText,
    bool IsNegative);

public sealed partial class ForecastViewModel : ObservableObject, IDisposable
{
    private readonly IForecastService _forecastService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;
    private readonly ToastNotificationService _toast;
    private readonly HashSet<string> _disabledIds = new(StringComparer.Ordinal);
    private bool _hasLoadedOnce;
    private bool _disposed;

    public bool IsSimulating { get; private set; }
    [ObservableProperty] public partial string BaseCurrency { get; set; } = "VND";

    public BatchObservableCollection<ForecastScenarioSummary> Scenarios { get; } = [];
    public BatchObservableCollection<ForecastItemToggle> WhatIfItems { get; } = [];
    public BatchObservableCollection<ForecastMonthDisplay> MonthRows { get; } = [];

    [ObservableProperty] public partial ForecastScenarioSummary? SelectedScenario { get; set; }
    [ObservableProperty] public partial bool CanDeleteSelectedScenario { get; set; }
    [ObservableProperty] public partial int HorizonMonths { get; set; } = 6;
    [ObservableProperty] public partial long SafetyBufferMinor { get; set; } = 10_000_000;
    [ObservableProperty] public partial decimal SafetyBufferDecimal { get; set; } = 10_000_000m;
    [ObservableProperty] public partial string CurrentLiquidText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string RiskAlertText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasRiskAlert { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ForecastChartPoint> ChartPoints { get; set; } = [];
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;

    public ForecastViewModel(
        IForecastService forecastService,
        IVaultService vaultService,
        LocalizationService loc,
        PrivacyMaskService privacyMask,
        ToastNotificationService toast)
    {
        _forecastService = forecastService;
        _vaultService = vaultService;
        _loc = loc;
        _privacyMask = privacyMask;
        _toast = toast;
        _privacyMask.MaskChanged += OnMaskChanged;
        _loc.LanguageChanged += OnExternalChanged;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
    }

    private void OnMaskChanged(object? sender, bool isMasked) =>
        UiThread.Run(() => { if (!_disposed) _ = SimulateAsync(); });
    private void OnExternalChanged(object? sender, string value) =>
        UiThread.Run(() => { if (!_disposed) _ = SimulateAsync(); });
    private void OnActiveVaultChanged(object? sender, string vaultId) =>
        UiThread.Run(() =>
        {
            if (!_disposed)
            {
                _hasLoadedOnce = false;
                SelectedScenario = null;
                _disabledIds.Clear();
                _ = SimulateAsync();
            }
        });

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _privacyMask.MaskChanged -= OnMaskChanged;
            _loc.LanguageChanged -= OnExternalChanged;
            _vaultService.ActiveVaultChanged -= OnActiveVaultChanged;
        }
    }

    private string ActiveVaultId => string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    [RelayCommand]
    public async Task SimulateAsync()
    {
        if (IsSimulating)
        {
            return;
        }

        IsSimulating = true;
        if (!_hasLoadedOnce)
        {
            IsLoading = true;
        }
        HasError = false;
        try
        {
            var scnRes = await _forecastService.ListScenariosAsync(ActiveVaultId);
            if (scnRes.IsSuccess && scnRes.Value is not null)
            {
                var prevId = SelectedScenario?.Id;
                Scenarios.ReplaceAll(scnRes.Value);
                SelectedScenario = Scenarios.FirstOrDefault(s => string.Equals(s.Id, prevId, StringComparison.Ordinal))
                    ?? Scenarios.FirstOrDefault();
                CanDeleteSelectedScenario = SelectedScenario is { IsBaseline: false };
            }

            var bufMinor = Math.Max(0L, SafetyBufferMinor);
            var res = await _forecastService.SimulateAsync(ActiveVaultId, HorizonMonths, bufMinor, _disabledIds, scenarioId: SelectedScenario?.Id);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : _loc.GetErrorMessage("Error.Internal.Unexpected", "Simulation failed.");
                HasError = true;
                return;
            }

            var sim = res.Value;
            BaseCurrency = sim.BaseCurrency;
            var lang = _loc.CurrentLanguage;
            var masked = _privacyMask.IsMasked;
            var divisor = string.Equals(sim.BaseCurrency, "USD", StringComparison.OrdinalIgnoreCase) ? 100m : 1m;
            string Fmt(long m) => LocaleFormatter.FormatMoney(m, sim.BaseCurrency, lang, masked);

            CurrentLiquidText = Fmt(sim.CurrentLiquidMinor);
            SafetyBufferDecimal = bufMinor / divisor;
            HasRiskAlert = sim.NegativeMonthsCount > 0 || sim.BelowBufferMonthsCount > 0;
            RiskAlertText = sim.NegativeMonthsCount > 0
                ? _loc.Format("Forecast.AlertNegative", "Cảnh báo dòng tiền: Có {0} tháng dự kiến bị âm số dư!", sim.NegativeMonthsCount)
                : sim.BelowBufferMonthsCount > 0
                    ? _loc.Format("Forecast.AlertBelowBuffer", "Cảnh báo: Có {0} tháng thấp hơn quỹ dự phòng an toàn.", sim.BelowBufferMonthsCount)
                    : string.Empty;

            ChartPoints = sim.Months.Select(m => new ForecastChartPoint(
                Label: m.MonthKey.Length >= 7 ? m.MonthKey[5..7] + "/" + m.MonthKey[2..4] : m.MonthKey,
                Balance: m.EndingBalanceMinor / divisor,
                TooltipText: $"{m.MonthKey}: {Fmt(m.EndingBalanceMinor)}")).ToList();

            var nextWhatIf = new List<ForecastItemToggle>(sim.Items.Count);
            foreach (var it in sim.Items)
            {
                nextWhatIf.Add(new ForecastItemToggle(
                    it.Id,
                    it.Name,
                    it.Kind.ToString(),
                    (it.Kind == ScenarioItemKind.Income ? "+" : "-") + Fmt(it.AmountMinor),
                    $"{it.StartMonth} · {_loc.Format("Forecast.DurationMonthsShort", "{0} tháng", it.DurationMonths)}",
                    !_disabledIds.Contains(it.Id)));
            }
            WhatIfItems.ReplaceAll(nextWhatIf);

            var nextMonths = new List<ForecastMonthDisplay>(sim.Months.Count);
            foreach (var m in sim.Months)
            {
                nextMonths.Add(new ForecastMonthDisplay(
                    m.MonthKey,
                    Fmt(m.ExpectedIncomeMinor),
                    Fmt(m.ExpectedExpenseMinor),
                    (m.WhatIfNetMinor >= 0 ? "+" : "") + Fmt(m.WhatIfNetMinor),
                    Fmt(m.EndingBalanceMinor),
                    m.IsNegative));
            }
            MonthRows.ReplaceAll(nextMonths);
            _hasLoadedOnce = true;
        }
        finally
        {
            IsLoading = false;
            IsSimulating = false;
        }
    }

    public async Task ToggleItemAsync(string itemId, bool enabled)
    {
        var currentlyEnabled = !_disabledIds.Contains(itemId);
        if (currentlyEnabled == enabled)
        {
            return;
        }

        if (enabled) _disabledIds.Remove(itemId);
        else _disabledIds.Add(itemId);
        await SimulateAsync();
    }

    public async Task ResetWhatIfAsync()
    {
        _disabledIds.Clear();
        await SimulateAsync();
    }

    public async Task AddWhatIfItemAsync(string name, ScenarioItemKind kind, long amountMinor, string startMonth, int durationMonths)
    {
        var res = await _forecastService.AddScenarioItemAsync(ActiveVaultId, name, kind, amountMinor, startMonth, durationMonths, scenarioId: SelectedScenario?.Id);
        if (res.IsSuccess)
        {
            _toast.ShowSuccess(_loc.GetString("Common.Add", "Đã thêm mục giả định."), name);
            await SimulateAsync();
        }
        else if (res.Error is { } err)
        {
            ErrorCode = err.Code;
            ErrorMessage = _loc.GetErrorMessage(err);
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }

    public async Task CreateScenarioAsync(string name)
    {
        var res = await _forecastService.CreateScenarioAsync(ActiveVaultId, name, HorizonMonths, SafetyBufferMinor);
        if (res.IsSuccess && res.Value is not null)
        {
            SelectedScenario = res.Value;
            _toast.ShowSuccess(_loc.GetString("Forecast.NewScenarioTitle", "Đã tạo kịch bản dự báo."), name);
            await SimulateAsync();
        }
        else if (res.Error is { } err)
        {
            ErrorCode = err.Code;
            ErrorMessage = _loc.GetErrorMessage(err);
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }

    public async Task DeleteSelectedScenarioAsync()
    {
        if (SelectedScenario is null || SelectedScenario.IsBaseline)
        {
            return;
        }

        var res = await _forecastService.DeleteScenarioAsync(ActiveVaultId, SelectedScenario.Id);
        if (res.IsSuccess)
        {
            SelectedScenario = null;
            _toast.ShowSuccess(_loc.GetString("Common.Delete", "Đã xóa kịch bản dự báo."));
            await SimulateAsync();
        }
        else if (res.Error is { } err)
        {
            ErrorCode = err.Code;
            ErrorMessage = _loc.GetErrorMessage(err);
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }

    public async Task DeleteWhatIfItemAsync(string itemId)
    {
        var res = await _forecastService.DeleteScenarioItemAsync(ActiveVaultId, itemId);
        if (res.IsSuccess)
        {
            _toast.ShowSuccess(_loc.GetString("Common.Delete", "Đã xóa mục giả định."));
            await SimulateAsync();
        }
        else if (res.Error is { } err)
        {
            ErrorCode = err.Code;
            ErrorMessage = _loc.GetErrorMessage(err);
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }
}
