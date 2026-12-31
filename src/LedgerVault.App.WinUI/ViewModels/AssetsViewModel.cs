using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Charts;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record AssetHoldingDisplayItem(
    string AccountId,
    string AccountName,
    string SubTypeLabel,
    string BookValueText,
    string ValuationText,
    string PnlText,
    string LastValuationDate,
    bool HasCustomValuation,
    string UpdateValuationLabel,
    bool IsNegativePnl = false,
    string Currency = "VND",
    bool IsSavings = false,
    string SavingsSummaryText = "",
    SavingsProfileSummary? SavingsProfile = null,
    long RawBookValueMinor = 0,
    decimal RawQuantity = 1m,
    long RawUnitPriceMinor = 0,
    bool SupportsMarketValuation = false)
{
    public bool CanSettleSavings =>
        IsSavings && SavingsProfile is not null && !string.Equals(SavingsProfile.Status, "SETTLED", StringComparison.OrdinalIgnoreCase);
}

public sealed partial class AssetsViewModel : ObservableObject, IDisposable
{
    private readonly IAssetService _assetService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;
    private readonly ToastNotificationService _toast;
    private bool _hasLoadedOnce;
    private bool _disposed;

    public BatchObservableCollection<AssetHoldingDisplayItem> Holdings { get; } = [];

    [ObservableProperty] public partial string TotalPortfolioText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string TotalPnlText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string TotalPnlTone { get; set; } = "Income";
    [ObservableProperty] public partial string ExpectedSavingsInterestText { get; set; } = "0 ₫";
    [ObservableProperty] public partial IReadOnlyList<AllocationSegment> AllocationSegments { get; set; } = [];
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;

    public AssetsViewModel(
        IAssetService assetService,
        IVaultService vaultService,
        LocalizationService loc,
        PrivacyMaskService privacyMask,
        ToastNotificationService toast)
    {
        _assetService = assetService;
        _vaultService = vaultService;
        _loc = loc;
        _privacyMask = privacyMask;
        _toast = toast;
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
    public async Task LoadAsync()
    {
        if (!_hasLoadedOnce)
        {
            IsLoading = true;
        }
        HasError = false;
        try
        {
            var res = await _assetService.GetPortfolioAsync(ActiveVaultId);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to load assets.";
                HasError = true;
                return;
            }

            var p = res.Value;
            var lang = _loc.CurrentLanguage;
            var masked = _privacyMask.IsMasked;
            string Fmt(long m, string? curr = null) => LocaleFormatter.FormatMoney(m, curr ?? p.BaseCurrency, lang, masked);

            TotalPortfolioText = Fmt(p.TotalPortfolioMinor);
            TotalPnlText = (p.TotalUnrealizedPnlMinor >= 0 ? "+" : "") + Fmt(p.TotalUnrealizedPnlMinor);
            TotalPnlTone = p.TotalUnrealizedPnlMinor < 0 ? "Expense" : "Income";
            ExpectedSavingsInterestText = Fmt(p.TotalExpectedSavingsInterestMinor);

            AllocationSegments = p.Allocations
                .Select(a => new AllocationSegment(LocalizeSubType(a.CategoryLabel), a.SharePercent, Fmt(a.TotalMinor), a.BrushKey))
                .ToList();

            var nextHoldings = new List<AssetHoldingDisplayItem>(p.Holdings.Count);
            foreach (var h in p.Holdings)
            {
                var isSavings = h.SubType == Domain.Enums.AccountSubType.Savings;
                var savSummary = string.Empty;
                if (isSavings && h.SavingsProfile is { } sp)
                {
                    var statusLabel = string.Equals(sp.Status, "SETTLED", StringComparison.OrdinalIgnoreCase)
                        ? _loc.GetString("Savings.Status.Settled", "Đã tất toán")
                        : sp.MaturityDate is not null
                            ? _loc.Format("Savings.MaturitySummary", "Đáo hạn {0}", sp.MaturityDate)
                            : _loc.GetString("Savings.NoTerm", "Không kỳ hạn");
                    savSummary = sp.ExpectedInterestMinor > 0
                        ? $"{sp.AnnualRatePercent:0.##}%/năm · {sp.TermMonths}T · {statusLabel} · +{Fmt(sp.ExpectedInterestMinor, h.Currency)}"
                        : $"{sp.AnnualRatePercent:0.##}%/năm · {sp.TermMonths}T · {statusLabel}";
                }

                var supportsValuation = h.SubType is Domain.Enums.AccountSubType.Gold or Domain.Enums.AccountSubType.Investment;
                var parsedQty = decimal.TryParse(h.QuantityText, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var q) && q > 0m ? q : 1m;
                nextHoldings.Add(new AssetHoldingDisplayItem(
                    h.AccountId,
                    h.AccountName,
                    LocalizeSubType(h.SubType.ToString()),
                    Fmt(h.BookValueMinor, h.Currency),
                    Fmt(h.LatestValuationMinor, h.Currency),
                    (h.UnrealizedPnlMinor >= 0 ? "+" : "") + Fmt(h.UnrealizedPnlMinor, h.Currency),
                    h.LastValuationDate,
                    h.LastValuationDate != "—",
                    _loc.GetString("Assets.UpdateValuationBtn", "Cập nhật giá"),
                    h.UnrealizedPnlMinor < 0,
                    h.Currency,
                    isSavings,
                    savSummary,
                    h.SavingsProfile,
                    h.BookValueMinor,
                    parsedQty,
                    h.UnitPriceMinor,
                    supportsValuation));
            }
            Holdings.ReplaceAll(nextHoldings);

            IsEmpty = Holdings.Count == 0;
            _hasLoadedOnce = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<bool> UpsertSavingsProfileAsync(UpsertSavingsProfileRequest req)
    {
        var res = await _assetService.UpsertSavingsProfileAsync(req);
        if (res.IsSuccess)
        {
            _toast.ShowSuccess(_loc.GetString("Common.Save", "Đã lưu cấu hình sổ tiết kiệm."));
            await LoadAsync();
            return true;
        }
        ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
        ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : _loc.GetString("Error.Internal.Unexpected", "Error");
        _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        return false;
    }

    public async Task<bool> SettleSavingsAsync(SettleSavingsRequest req)
    {
        var res = await _assetService.SettleSavingsAsync(req);
        if (res.IsSuccess)
        {
            _toast.ShowSuccess(_loc.GetString("Savings.Settle.Title", "Đã xử lý tất toán sổ tiết kiệm."));
            await LoadAsync();
            return true;
        }
        ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
        ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : _loc.GetString("Error.Internal.Unexpected", "Error");
        _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        return false;
    }

    public long CalculateMaturityInterest(long principalMinor, decimal annualRatePercent, int termDays) =>
        _assetService.CalculateSavingsMaturityInterest(principalMinor, annualRatePercent, termDays);

    public async Task UpdateValuationAsync(string accountId, decimal quantity, long unitPriceMinor)
    {
        var today = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd");
        var res = await _assetService.RecordValuationAsync(ActiveVaultId, accountId, today, quantity, unitPriceMinor);
        if (res.IsSuccess)
        {
            _toast.ShowSuccess(_loc.GetString("Assets.UpdateValuationBtn", "Đã cập nhật giá thị trường."));
            await LoadAsync();
        }
        else if (res.Error is { } err)
        {
            ErrorCode = err.Code;
            ErrorMessage = _loc.GetErrorMessage(err);
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }

    private string LocalizeSubType(string subType) => subType switch
    {
        "Cash" => _loc.GetString("Accounts.SubType.Cash", "Tiền mặt"),
        "Bank" => _loc.GetString("Accounts.SubType.Bank", "Ngân hàng"),
        "CreditCard" => _loc.GetString("Accounts.SubType.CreditCard", "Thẻ tín dụng"),
        "Savings" => _loc.GetString("Accounts.SubType.Savings", "Tiết kiệm"),
        "Investment" => _loc.GetString("Accounts.SubType.Investment", "Đầu tư"),
        "Gold" => _loc.GetString("Accounts.SubType.Gold", "Vàng"),
        "Loan" => _loc.GetString("Accounts.SubType.Loan", "Khoản vay"),
        _ => subType
    };

    public async Task DeleteValuationsAsync(string accountId)
    {
        var res = await _assetService.DeleteValuationsAsync(ActiveVaultId, accountId);
        if (res.IsSuccess)
        {
            _toast.ShowSuccess(_loc.GetString("Common.Delete", "Đã đặt lại định giá tài sản."));
            await LoadAsync();
        }
        else
        {
            ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to reset asset valuation.";
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }
}
