using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Enums;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record TransactionListItem(
    string Id,
    string EntryDate,
    string Description,
    EntryStatus Status,
    EntryType EntryType,
    int Version,
    long TotalDebitMinor,
    string Currency,
    int LineCount,
    string AccountsSummary,
    string FormattedAmount,
    string StatusLabel,
    string EntryTypeLabel,
    bool CanReconcile,
    bool CanReverse,
    bool CanVoid,
    string? Notes = null);

public sealed record TransactionLineDisplay(
    string AccountName,
    string DirectionLabel,
    string FormattedAmount,
    string Memo);

public sealed partial class TransactionsViewModel : ObservableObject, IDisposable
{
    private readonly ILedgerService _ledgerService;
    private readonly IAccountService _accountService;
    private readonly IVaultService _vaultService;
    private readonly IFxRateService _fxRateService;
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;
    private readonly ToastNotificationService _toast;
    private CancellationTokenSource? _cts;
    private string? _bootstrappedVaultId;
    private bool _disposed;
    private bool _hasLoadedOnce;
    private List<TransactionListItem> _allEntries = [];

    public Controls.Shared.BatchObservableCollection<TransactionListItem> Entries { get; } = [];
    public Controls.Shared.BatchObservableCollection<AccountSummary> AvailableAccounts { get; } = [];
    public Controls.Shared.BatchObservableCollection<TransactionLineDisplay> SelectedEntryLines { get; } = [];

    [ObservableProperty] public partial TransactionListItem? SelectedEntry { get; set; }
    [ObservableProperty] public partial bool HasSelectedEntry { get; set; }
    [ObservableProperty] public partial string ActiveFilterKey { get; set; } = "ALL";
    [ObservableProperty] public partial string? FilterAccountName { get; set; }
    [ObservableProperty] public partial string? SelectedDateFilter { get; set; }
    [ObservableProperty] public partial int CurrentPage { get; set; } = 1;
    [ObservableProperty] public partial int PageSize { get; set; } = 20;
    [ObservableProperty] public partial int TotalFilteredCount { get; set; }

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool IsFilteredEmpty { get; set; }
    [ObservableProperty] public partial bool IsPopulated { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string TotalCountText { get; set; } = "0";
    [ObservableProperty] public partial string TotalVolumeText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string StatusNoticeText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasStatusNotice { get; set; }

    public AppError? LastError { get; private set; }
    public event EventHandler<AppError>? ErrorOccurred;

    public TransactionsViewModel(
        ILedgerService ledgerService,
        IAccountService accountService,
        IVaultService vaultService,
        IFxRateService fxRateService,
        IDatabaseBootstrapper bootstrapper,
        LocalizationService loc,
        PrivacyMaskService privacyMask,
        ToastNotificationService toast)
    {
        _ledgerService = ledgerService;
        _accountService = accountService;
        _vaultService = vaultService;
        _fxRateService = fxRateService;
        _bootstrapper = bootstrapper;
        _loc = loc;
        _privacyMask = privacyMask;
        _toast = toast;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        _privacyMask.MaskChanged += OnMaskChanged;
    }

    private string ActiveVaultId =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    private void OnActiveVaultChanged(object? sender, string vaultId) =>
        UiThread.Run(() =>
        {
            if (!_disposed)
            {
                _bootstrappedVaultId = null;
                _hasLoadedOnce = false;
                SelectedEntry = null;
                HasSelectedEntry = false;
                SelectedEntryLines.Clear();
                CurrentPage = 1;
                _ = LoadAsync();
            }
        });

    private void OnLanguageChanged(object? sender, string lang) =>
        UiThread.Run(() => { if (!_disposed) _ = LoadAsync(); });

    private void OnMaskChanged(object? sender, bool isMasked) =>
        UiThread.Run(() => { if (!_disposed) _ = LoadAsync(); });

    partial void OnActiveFilterKeyChanged(string value)
    {
        CurrentPage = 1;
        if (_hasLoadedOnce && !_disposed)
        {
            _ = LoadAsync();
        }
    }

    partial void OnSelectedDateFilterChanged(string? value)
    {
        CurrentPage = 1;
        if (_hasLoadedOnce && !_disposed)
        {
            _ = LoadAsync();
        }
    }

    partial void OnFilterAccountNameChanged(string? value)
    {
        CurrentPage = 1;
        if (_hasLoadedOnce && !_disposed)
        {
            _ = LoadAsync();
        }
    }

    public void SetPage(int page)
    {
        CurrentPage = Math.Max(1, page);
        if (!_disposed)
        {
            _ = LoadAsync();
        }
    }

    public void SetPageSize(int pageSize)
    {
        PageSize = Math.Max(1, pageSize);
        CurrentPage = 1;
        if (!_disposed)
        {
            _ = LoadAsync();
        }
    }

    public void ApplyFilters()
    {
        var query = SearchQuery?.Trim() ?? string.Empty;
        var filtered = _allEntries.Where(item =>
        {
            if (!string.IsNullOrWhiteSpace(SelectedDateFilter) &&
                !string.Equals(item.EntryDate, SelectedDateFilter, StringComparison.Ordinal))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(FilterAccountName) &&
                !item.AccountsSummary.Contains(FilterAccountName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(query) &&
                !item.Description.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !item.AccountsSummary.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }).ToList();

        Entries.ReplaceAll(filtered);
        var dominantCurrency = filtered.FirstOrDefault()?.Currency ?? "VND";
        long totalVolume = 0;
        foreach (var item in filtered)
        {
            if (string.Equals(item.Currency, dominantCurrency, StringComparison.OrdinalIgnoreCase) &&
                item.Status is EntryStatus.Posted or EntryStatus.Reconciled)
            {
                totalVolume += item.TotalDebitMinor;
            }
        }

        var hasActiveFilter = ActiveFilterKey != "ALL"
            || !string.IsNullOrWhiteSpace(SelectedDateFilter)
            || !string.IsNullOrWhiteSpace(FilterAccountName)
            || !string.IsNullOrEmpty(query);

        TotalCountText = TotalFilteredCount.ToString(CultureInfo.InvariantCulture);
        TotalVolumeText = _privacyMask.Apply(LocaleFormatter.FormatMoney(totalVolume, dominantCurrency, _loc.CurrentLanguage));

        IsEmpty = TotalFilteredCount == 0 && !hasActiveFilter;
        IsFilteredEmpty = Entries.Count == 0 && hasActiveFilter;
        IsPopulated = Entries.Count > 0;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancelPending();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        if (!_hasLoadedOnce)
        {
            IsLoading = true;
            IsEmpty = false;
            IsFilteredEmpty = false;
            IsPopulated = false;
        }
        ClearError();

        try
        {
            var vaultId = ActiveVaultId;
            if (!string.Equals(_bootstrappedVaultId, vaultId, StringComparison.Ordinal))
            {
                var bootRes = await _bootstrapper.BootstrapAsync(vaultId, ct);
                if (!bootRes.IsSuccess)
                {
                    ShowError(bootRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                    return;
                }
                _bootstrappedVaultId = vaultId;
            }

            var accountsRes = await _accountService.ListAccountsAsync(vaultId, includeArchived: false, ct);
            if (accountsRes.IsSuccess && accountsRes.Value is not null)
            {
                AvailableAccounts.ReplaceAll(accountsRes.Value);
            }

            string? statusFilter = ActiveFilterKey switch
            {
                "RECONCILED" => "RECONCILED",
                "POSTED" => "POSTED",
                "VOIDED" => "VOIDED",
                _ => null
            };
            string? entryTypeFilter = ActiveFilterKey switch
            {
                "STANDARD" => "STANDARD",
                "TRANSFER" => "TRANSFER",
                _ => null
            };

            var pagedRes = await _ledgerService.ListJournalEntriesPagedAsync(
                vaultId,
                SearchQuery,
                statusFilter,
                entryTypeFilter,
                CurrentPage,
                PageSize,
                ct,
                entryDateFilter: SelectedDateFilter,
                accountNameFilter: FilterAccountName);
            if (!pagedRes.IsSuccess || pagedRes.Value is null)
            {
                ShowError(pagedRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                return;
            }

            TotalFilteredCount = pagedRes.Value.TotalCount;

            var lang = _loc.CurrentLanguage;
            _allEntries.Clear();

            foreach (var s in pagedRes.Value.Items)
            {
                var entry = s.Entry;
                var formatted = _privacyMask.Apply(LocaleFormatter.FormatMoney(s.TotalDebitMinor, s.Currency, lang));
                _allEntries.Add(new TransactionListItem(
                    Id: entry.Id,
                    EntryDate: entry.EntryDate,
                    Description: entry.Description,
                    Status: entry.Status,
                    EntryType: entry.EntryType,
                    Version: entry.Version,
                    TotalDebitMinor: s.TotalDebitMinor,
                    Currency: s.Currency,
                    LineCount: s.LineCount,
                    AccountsSummary: s.AccountsSummary,
                    FormattedAmount: formatted,
                    StatusLabel: GetStatusLabel(entry.Status),
                    EntryTypeLabel: GetEntryTypeLabel(entry.EntryType),
                    CanReconcile: entry.Status == EntryStatus.Posted,
                    CanReverse: entry.Status is EntryStatus.Posted or EntryStatus.Reconciled,
                    CanVoid: entry.Status == EntryStatus.Posted,
                    Notes: entry.Notes));
            }

            _hasLoadedOnce = true;
            ApplyFilters();

            // Refresh selected inspector item & lines so status/version/privacy mask never go stale after mutations
            if (SelectedEntry is not null)
            {
                var refreshed = _allEntries.FirstOrDefault(e => string.Equals(e.Id, SelectedEntry.Id, StringComparison.Ordinal));
                if (refreshed is not null)
                {
                    await SelectEntryAsync(refreshed);
                }
                else
                {
                    SelectedEntry = null;
                    HasSelectedEntry = false;
                    SelectedEntryLines.Clear();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly.
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<Result<LedgerVault.Domain.Entities.JournalEntry>> CreateTransferAsync(
        string fromAccountId,
        string toAccountId,
        string currency,
        long amountMinor,
        string entryDate,
        string description,
        string? notes)
    {
        ClearError();
        ClearStatusNotice();

        if (string.Equals(fromAccountId, toAccountId, StringComparison.Ordinal))
        {
            var err = ErrorCatalog.Create(ErrorCodes.ValidationRequired);
            ShowError(err);
            return Result<LedgerVault.Domain.Entities.JournalEntry>.Fail(err);
        }

        var fxRes = await _fxRateService.ConvertToBaseAsync(ActiveVaultId, amountMinor, currency);
        var baseMinor = fxRes.IsSuccess && fxRes.Value is not null ? fxRes.Value.BaseAmountMinor : amountMinor;
        var rateText = fxRes.IsSuccess && fxRes.Value is not null ? fxRes.Value.RateText : "1";

        var lines = new List<JournalLineInput>
        {
            new(toAccountId, null, LineDirection.Debit, amountMinor, currency, baseMinor, rateText, description),
            new(fromAccountId, null, LineDirection.Credit, amountMinor, currency, baseMinor, rateText, description)
        };

        var res = await _ledgerService.PostJournalEntryAsync(new PostJournalEntryRequest(
            VaultId: ActiveVaultId,
            EntryDate: entryDate,
            Description: description,
            EntryType: EntryType.Transfer,
            Lines: lines,
            Notes: notes));

        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return res;
        }

        await LoadAsync();
        ShowStatusNotice(_loc.GetString("Transactions.CreatedSuccess", "Journal entry posted."));
        return res;
    }

    public async Task<bool> ReconcileAsync(TransactionListItem item)
    {
        ClearError();
        ClearStatusNotice();
        var res = await _ledgerService.ReconcileEntryAsync(ActiveVaultId, item.Id, item.Version);
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        await LoadAsync();
        ShowStatusNotice(_loc.GetString("Transactions.ReconciledSuccess", "Entry reconciled and locked."));
        return true;
    }

    public async Task<bool> ReverseAsync(TransactionListItem item)
    {
        ClearError();
        ClearStatusNotice();
        var today = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var res = await _ledgerService.ReverseEntryAsync(ActiveVaultId, item.Id, today, item.Version);
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        await LoadAsync();
        ShowStatusNotice(_loc.GetString("Transactions.ReversedSuccess", "Reversal entry posted."));
        return true;
    }

    [ObservableProperty] public partial bool CanEditSelectedEntry { get; set; }
    [ObservableProperty] public partial bool CanUnreconcileSelectedEntry { get; set; }

    public async Task<bool> UnreconcileAsync(TransactionListItem item)
    {
        ClearError();
        ClearStatusNotice();
        var res = await _ledgerService.UnreconcileEntryAsync(ActiveVaultId, item.Id, item.Version);
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        await LoadAsync();
        ShowStatusNotice(_loc.GetString("Transactions.UnreconciledSuccess", "Đã mở khóa đối soát bút toán."));
        return true;
    }

    public async Task<bool> UpdateEntryHeaderAsync(TransactionListItem item, string entryDate, string description, string? notes)
    {
        ClearError();
        ClearStatusNotice();
        var res = await _ledgerService.UpdateJournalEntryAsync(new Application.Validation.UpdateJournalEntryRequest(
            ActiveVaultId, item.Id, item.Version, entryDate, description, notes));
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        await LoadAsync();
        ShowStatusNotice(_loc.GetString("Transactions.UpdatedSuccess", "Đã cập nhật bút toán."));
        return true;
    }

    public async Task<bool> VoidAsync(TransactionListItem item)
    {
        ClearError();
        ClearStatusNotice();
        var res = await _ledgerService.VoidEntryAsync(ActiveVaultId, item.Id, item.Version);
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        await LoadAsync();
        ShowStatusNotice(_loc.GetString("Transactions.VoidedSuccess", "Entry voided."));
        return true;
    }

    private string GetStatusLabel(EntryStatus status) => status switch
    {
        EntryStatus.Posted => _loc.GetString("Transactions.Status.Posted", "POSTED"),
        EntryStatus.Reconciled => _loc.GetString("Transactions.Status.Reconciled", "RECONCILED"),
        EntryStatus.Reversed => _loc.GetString("Transactions.Status.Reversed", "REVERSED"),
        EntryStatus.Voided => _loc.GetString("Transactions.Status.Voided", "VOIDED"),
        _ => _loc.GetString("Transactions.Status.Draft", "DRAFT")
    };

    public async Task SelectEntryAsync(TransactionListItem? item)
    {
        SelectedEntry = item;
        HasSelectedEntry = item is not null;
        CanEditSelectedEntry = item is { Status: EntryStatus.Posted };
        CanUnreconcileSelectedEntry = item is { Status: EntryStatus.Reconciled };
        SelectedEntryLines.Clear();
        if (item is null)
        {
            return;
        }

        var linesRes = await _ledgerService.GetEntryLinesAsync(ActiveVaultId, item.Id);
        if (!linesRes.IsSuccess || linesRes.Value is null)
        {
            return;
        }

        var accLookup = AvailableAccounts.ToDictionary(a => a.Account.Id, a => a.Account.Name, StringComparer.Ordinal);
        var masked = _privacyMask.IsMasked;
        var lang = _loc.CurrentLanguage;

        var displayLines = new List<TransactionLineDisplay>(linesRes.Value.Count);
        foreach (var line in linesRes.Value)
        {
            var accName = accLookup.TryGetValue(line.AccountId, out var n) ? n : line.AccountId;
            var dirLabel = line.Direction == LineDirection.Debit ? "DR" : "CR";
            var amt = LocaleFormatter.FormatMoney(line.AmountMinor, line.Currency, lang, masked);
            displayLines.Add(new TransactionLineDisplay(accName, dirLabel, amt, line.Memo ?? string.Empty));
        }
        SelectedEntryLines.ReplaceAll(displayLines);
    }

    private string GetEntryTypeLabel(EntryType type) => type switch
    {
        EntryType.Transfer => _loc.GetString("Transactions.Type.Transfer", "Transfer"),
        EntryType.Split => _loc.GetString("Transactions.Type.Split", "Split"),
        EntryType.Opening => _loc.GetString("Transactions.Type.Opening", "Opening"),
        EntryType.Reversal => _loc.GetString("Transactions.Type.Reversal", "Reversal"),
        EntryType.Adjustment => _loc.GetString("Transactions.Type.Adjustment", "Adjustment"),
        _ => _loc.GetString("Transactions.Type.Standard", "Standard")
    };

    private void ShowError(AppError error)
    {
        LastError = error;
        ErrorCode = error.Code;
        ErrorMessage = _loc.GetErrorMessage(error);
        HasError = true;
        _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        ErrorOccurred?.Invoke(this, error);
    }

    private void ClearError()
    {
        LastError = null;
        HasError = false;
        ErrorCode = string.Empty;
        ErrorMessage = string.Empty;
    }

    private void ShowStatusNotice(string message)
    {
        StatusNoticeText = message;
        HasStatusNotice = false;
        _toast.ShowSuccess(message);
    }

    private void ClearStatusNotice()
    {
        StatusNoticeText = string.Empty;
        HasStatusNotice = false;
    }

    private void CancelPending()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelPending();
        _vaultService.ActiveVaultChanged -= OnActiveVaultChanged;
        _loc.LanguageChanged -= OnLanguageChanged;
        _privacyMask.MaskChanged -= OnMaskChanged;
    }
}
