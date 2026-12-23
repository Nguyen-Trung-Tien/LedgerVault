using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Charts;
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
    string UpdateValuationLabel);

public sealed partial class AssetsViewModel : ObservableObject
{
    private readonly IAssetService _assetService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;

    public ObservableCollection<AssetHoldingDisplayItem> Holdings { get; } = [];

    [ObservableProperty] public partial string TotalPortfolioText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string TotalPnlText { get; set; } = "0 ₫";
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
        PrivacyMaskService privacyMask)
    {
        _assetService = assetService;
        _vaultService = vaultService;
        _loc = loc;
        _privacyMask = privacyMask;
    }

    private string ActiveVaultId => string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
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

            AllocationSegments = p.Allocations
                .Select(a => new AllocationSegment(a.CategoryLabel, a.SharePercent, Fmt(a.TotalMinor), a.BrushKey))
                .ToList();

            Holdings.Clear();
            foreach (var h in p.Holdings)
            {
                Holdings.Add(new AssetHoldingDisplayItem(
                    h.AccountId,
                    h.AccountName,
                    h.SubType.ToString(),
                    Fmt(h.BookValueMinor, h.Currency),
                    Fmt(h.LatestValuationMinor, h.Currency),
                    (h.UnrealizedPnlMinor >= 0 ? "+" : "") + Fmt(h.UnrealizedPnlMinor, h.Currency),
                    h.LastValuationDate,
                    h.LastValuationDate != "—",
                    _loc.GetString("Assets.UpdateValuationBtn", "Cập nhật giá")));
            }

            IsEmpty = Holdings.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task UpdateValuationAsync(string accountId, decimal quantity, long unitPriceMinor)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");
        var res = await _assetService.RecordValuationAsync(ActiveVaultId, accountId, today, quantity, unitPriceMinor);
        if (res.IsSuccess)
        {
            await LoadAsync();
        }
    }

    public async Task DeleteValuationsAsync(string accountId)
    {
        var res = await _assetService.DeleteValuationsAsync(ActiveVaultId, accountId);
        if (res.IsSuccess)
        {
            await LoadAsync();
        }
        else
        {
            ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to reset asset valuation.";
            HasError = true;
        }
    }
}
