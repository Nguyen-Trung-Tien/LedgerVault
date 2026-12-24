using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed partial class ReceiptVaultViewModel : ObservableObject, IDisposable
{
    private readonly IReceiptVaultService _receiptService;
    private readonly ILedgerService _ledgerService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private bool _disposed;

    private readonly List<Receipt> _allReceipts = [];

    public ObservableCollection<Receipt> Receipts { get; } = [];
    public ObservableCollection<JournalEntrySummary> RecentEntries { get; } = [];

    [ObservableProperty] public partial int CurrentPage { get; set; } = 1;
    [ObservableProperty] public partial int PageSize { get; set; } = 12;
    [ObservableProperty] public partial int TotalReceiptsCount { get; set; }

    [ObservableProperty] public partial Receipt? SelectedReceipt { get; set; }
    [ObservableProperty] public partial bool HasSelectedReceipt { get; set; }
    [ObservableProperty] public partial string CacheUsageText { get; set; } = "0.0 / 20.0 MB";
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasStatusMessage { get; set; }

    public ReceiptVaultViewModel(
        IReceiptVaultService receiptService,
        ILedgerService ledgerService,
        IVaultService vaultService,
        LocalizationService loc)
    {
        _receiptService = receiptService;
        _ledgerService = ledgerService;
        _vaultService = vaultService;
        _loc = loc;
        _loc.LanguageChanged += OnExternalChanged;
        _vaultService.ActiveVaultChanged += OnExternalChanged;
    }

    private void OnExternalChanged(object? sender, string value) => _ = LoadAsync();

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _loc.LanguageChanged -= OnExternalChanged;
            _vaultService.ActiveVaultChanged -= OnExternalChanged;
        }
    }

    private string ActiveVaultId => string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        HasError = false;
        try
        {
            var entriesRes = await _ledgerService.ListJournalEntriesAsync(ActiveVaultId, null, 50);
            RecentEntries.Clear();
            if (entriesRes.IsSuccess && entriesRes.Value is not null)
            {
                foreach (var e in entriesRes.Value) RecentEntries.Add(e);
            }

            var res = await _receiptService.ListReceiptsAsync(ActiveVaultId);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = res.Error is { } err ? _loc.GetErrorMessage(err) : "Failed to load receipts.";
                HasError = true;
                return;
            }

            _allReceipts.Clear();
            _allReceipts.AddRange(res.Value);
            TotalReceiptsCount = _allReceipts.Count;
            RefreshReceiptsPage();
            IsEmpty = _allReceipts.Count == 0;
            UpdateCacheText();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<byte[]?> SelectAndDecryptAsync(Receipt receipt)
    {
        SelectedReceipt = receipt;
        HasSelectedReceipt = true;
        var res = await _receiptService.DecryptReceiptBytesAsync(ActiveVaultId, receipt.Id);
        UpdateCacheText();
        if (!res.IsSuccess)
        {
            ErrorCode = res.Error?.Code ?? "CRYPTO_DECRYPT_FAILED";
            ErrorMessage = res.Error is { } err ? _loc.GetErrorMessage(err) : "Decrypt failed.";
            HasError = true;
            return null;
        }

        return res.Value;
    }

    public async Task StoreAsync(string entryId, string filePath)
    {
        var res = await _receiptService.StoreReceiptAsync(ActiveVaultId, entryId, filePath);
        if (!res.IsSuccess)
        {
            ErrorCode = res.Error?.Code ?? "IO_IMAGE_DECODE_FAILED";
            ErrorMessage = res.Error is { } err ? _loc.GetErrorMessage(err) : "Store failed.";
            HasError = true;
            return;
        }

        StatusMessage = _loc.GetString("Receipts.StoredSuccess", "Receipt encrypted (AES-256-GCM) and stored.");
        HasStatusMessage = true;
        await LoadAsync();
    }

    public async Task DeleteSelectedAsync()
    {
        if (SelectedReceipt is null) return;
        var res = await _receiptService.DeleteReceiptAsync(ActiveVaultId, SelectedReceipt.Id);
        if (!res.IsSuccess)
        {
            ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
            ErrorMessage = res.Error is { } err ? _loc.GetErrorMessage(err) : _loc.GetErrorMessage("Error.Internal.Unexpected", "Delete failed.");
            HasError = true;
            return;
        }

        SelectedReceipt = null;
        HasSelectedReceipt = false;
        await LoadAsync();
    }

    public void SetPage(int page)
    {
        CurrentPage = Math.Max(1, page);
        RefreshReceiptsPage();
    }

    public void SetPageSize(int pageSize)
    {
        PageSize = Math.Max(1, pageSize);
        CurrentPage = 1;
        RefreshReceiptsPage();
    }

    private void RefreshReceiptsPage()
    {
        var pageItems = PaginationBar.Slice(_allReceipts, CurrentPage, PageSize, out var clampedPage, out _);
        CurrentPage = clampedPage;
        Receipts.Clear();
        foreach (var r in pageItems)
        {
            Receipts.Add(r);
        }
    }

    public void UpdateCacheText()
    {
        var mb = _receiptService.CurrentCacheBytes / (1024m * 1024m);
        CacheUsageText = $"{mb:0.0} / 20.0 MB LRU";
    }
}
