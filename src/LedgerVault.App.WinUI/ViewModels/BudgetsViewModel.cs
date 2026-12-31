using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record BudgetEnvelopeDisplayItem(
    string EnvelopeId,
    string CategoryId,
    string CategoryName,
    long AllocatedMinor,
    bool RolloverEnabled,
    string AllocatedText,
    string SpentText,
    string RemainingText,
    string DailyBurnText,
    string ProjectedText,
    double UsagePercent,
    string AlertLevel);

public sealed partial class BudgetsViewModel : ObservableObject, IDisposable
{
    private readonly IBudgetService _budgetService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;
    private readonly ToastNotificationService _toast;
    private DateOnly _currentMonth = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
    private bool _hasLoadedOnce;
    private bool _disposed;

    public BatchObservableCollection<BudgetEnvelopeDisplayItem> Envelopes { get; } = [];
    public BatchObservableCollection<Category> UnallocatedCategories { get; } = [];
    public string BaseCurrency { get; private set; } = "VND";

    [ObservableProperty] public partial string MonthKey { get; set; } = string.Empty;
    [ObservableProperty] public partial string TotalAllocatedText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string TotalSpentText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string TotalRemainingText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string PaceSummaryText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasStatusMessage { get; set; }

    public BudgetsViewModel(
        IBudgetService budgetService,
        IVaultService vaultService,
        LocalizationService loc,
        PrivacyMaskService privacyMask,
        ToastNotificationService toast)
    {
        _budgetService = budgetService;
        _vaultService = vaultService;
        _loc = loc;
        _privacyMask = privacyMask;
        _toast = toast;
        MonthKey = _currentMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        _privacyMask.MaskChanged += OnMaskChanged;
        _loc.LanguageChanged += OnExternalChanged;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
    }

    private void OnMaskChanged(object? sender, bool isMasked) =>
        UiThread.Run(() => { if (!_disposed) _ = LoadAsync(); });
    private void OnExternalChanged(object? sender, string value) =>
        UiThread.Run(() => { if (!_disposed) _ = LoadAsync(); });
    private void OnActiveVaultChanged(object? sender, string vaultId) =>
        UiThread.Run(() =>
        {
            if (!_disposed)
            {
                _hasLoadedOnce = false;
                _ = LoadAsync();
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
    public async Task SetMonthAsync(DateOnly date)
    {
        _currentMonth = new DateOnly(date.Year, date.Month, 1);
        await LoadAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (!_hasLoadedOnce)
        {
            IsLoading = true;
        }
        HasError = false;
        try
        {
            MonthKey = _currentMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            var res = await _budgetService.GetMonthOverviewAsync(ActiveVaultId, MonthKey);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to load budgets.";
                HasError = true;
                return;
            }

            var ov = res.Value;
            BaseCurrency = string.IsNullOrWhiteSpace(ov.BaseCurrency) ? "VND" : ov.BaseCurrency;
            var lang = _loc.CurrentLanguage;
            var masked = _privacyMask.IsMasked;
            string Fmt(long m) => LocaleFormatter.FormatMoney(m, ov.BaseCurrency, lang, masked);

            TotalAllocatedText = Fmt(ov.TotalAllocatedMinor);
            TotalSpentText = Fmt(ov.TotalSpentMinor);
            TotalRemainingText = Fmt(ov.TotalRemainingMinor);
            PaceSummaryText = _loc.Format("Budgets.PaceSummary", "Ngày {0} / {1}", ov.DayOfMonth, ov.DaysInMonth);

            var perDaySuffix = _loc.GetString("Budgets.PerDaySuffix", "/ngày");
            var nextEnvelopes = new List<BudgetEnvelopeDisplayItem>(ov.Envelopes.Count);
            foreach (var env in ov.Envelopes)
            {
                nextEnvelopes.Add(new BudgetEnvelopeDisplayItem(
                    env.EnvelopeId,
                    env.CategoryId,
                    env.CategoryName,
                    env.AllocatedMinor,
                    env.RolloverEnabled,
                    Fmt(env.EffectiveBudgetMinor),
                    Fmt(env.SpentMinor),
                    Fmt(env.RemainingMinor),
                    Fmt(env.DailyBurnRateMinor) + perDaySuffix,
                    Fmt(env.ProjectedMonthEndMinor),
                    Math.Clamp((double)env.UsagePercent, 0, 100),
                    env.AlertLevel));
            }
            Envelopes.ReplaceAll(nextEnvelopes);
            UnallocatedCategories.ReplaceAll(ov.UnallocatedCategories);

            IsEmpty = Envelopes.Count == 0;
            _hasLoadedOnce = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task PreviousMonthAsync()
    {
        _currentMonth = _currentMonth.AddMonths(-1);
        await LoadAsync();
    }

    [RelayCommand]
    public async Task NextMonthAsync()
    {
        _currentMonth = _currentMonth.AddMonths(1);
        await LoadAsync();
    }

    [RelayCommand]
    public async Task RolloverToNextMonthAsync()
    {
        var res = await _budgetService.RolloverMonthAsync(ActiveVaultId, MonthKey);
        if (res.IsSuccess)
        {
            StatusMessage = _loc.Format("Budgets.RolloverSuccess", "Đã chuyển {0} phong bì sang tháng {1}.", res.Value, $"{_currentMonth.AddMonths(1):yyyy-MM}");
            HasStatusMessage = true;
            _toast.ShowSuccess(StatusMessage);
        }
        else if (res.Error is { } err)
        {
            ErrorCode = err.Code;
            ErrorMessage = _loc.GetErrorMessage(err);
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }

    public async Task SaveEnvelopeAsync(string categoryId, long allocatedMinor, bool rolloverEnabled)
    {
        var res = await _budgetService.UpsertEnvelopeAsync(ActiveVaultId, MonthKey, categoryId, allocatedMinor, rolloverEnabled);
        if (res.IsSuccess)
        {
            StatusMessage = _loc.GetString("Budgets.Saved", "Budget envelope saved.");
            HasStatusMessage = true;
            _toast.ShowSuccess(StatusMessage);
            await LoadAsync();
        }
        else if (res.Error is { } err)
        {
            ErrorCode = err.Code;
            ErrorMessage = _loc.GetErrorMessage(err);
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }

    public async Task DeleteEnvelopeAsync(string envelopeId)
    {
        var res = await _budgetService.DeleteEnvelopeAsync(ActiveVaultId, envelopeId);
        if (res.IsSuccess)
        {
            StatusMessage = _loc.GetString("Budgets.Deleted", "Đã xóa phong bì ngân sách.");
            HasStatusMessage = true;
            _toast.ShowSuccess(StatusMessage);
            await LoadAsync();
        }
        else
        {
            ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to delete budget envelope.";
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }
}
