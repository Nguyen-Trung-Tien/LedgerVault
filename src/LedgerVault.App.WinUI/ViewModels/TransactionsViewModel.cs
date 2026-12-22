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
    bool CanVoid);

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
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;
    private CancellationTokenSource? _cts;
    private string? _bootstrappedVaultId;
    private bool _disposed;

    public ObservableCollection<TransactionListItem> Entries { get; } = [];
    public ObservableCollection<AccountSummary> AvailableAccounts { get; } = [];
    public ObservableCollection<TransactionLineDisplay> SelectedEntryLines { get; } = [];

    [ObservableProperty] public partial TransactionListItem? SelectedEntry { get; set; }
    [ObservableProperty] public partial bool HasSelectedEntry { get; set; }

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
        IDatabaseBootstrapper bootstrapper,
        LocalizationService loc,
        PrivacyMaskService privacyMask)
    {
        _ledgerService = ledgerService;
        _accountService = accountService;
        _vaultService = vaultService;
        _bootstrapper = bootstrapper;
        _loc = loc;
        _privacyMask = privacyMask;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        _privacyMask.MaskChanged += OnMaskChanged;
    }

    private string ActiveVaultId =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    private void OnActiveVaultChanged(object? sender, string vaultId)
    {
        if (!_disposed)
        {
            _bootstrappedVaultId = null;
            _ = LoadAsync();
        }
    }

    private void OnLanguageChanged(object? sender, string lang)
    {
        if (!_disposed)
        {
            _ = LoadAsync();
        }
    }

    private void OnMaskChanged(object? sender, bool isMasked)
    {
        if (!_disposed)
        {
            _ = LoadAsync();
        }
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

        IsLoading = true;
        IsEmpty = false;
        IsFilteredEmpty = false;
        IsPopulated = false;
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
                AvailableAccounts.Clear();
                foreach (var acc in accountsRes.Value)
                {
                    AvailableAccounts.Add(acc);
                }
            }

            var listRes = await _ledgerService.ListJournalEntriesAsync(vaultId, SearchQuery, limit: 250, ct);
            if (!listRes.IsSuccess || listRes.Value is null)
            {
                ShowError(listRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                return;
            }

            var lang = _loc.CurrentLanguage;
            Entries.Clear();
            long totalVnd = 0;

            foreach (var s in listRes.Value)
            {
                var entry = s.Entry;
                if (string.Equals(s.Currency, "VND", StringComparison.OrdinalIgnoreCase) &&
                    entry.Status is EntryStatus.Posted or EntryStatus.Reconciled)
                {
                    totalVnd += s.TotalDebitMinor;
                }

                var formatted = _privacyMask.Apply(LocaleFormatter.FormatMoney(s.TotalDebitMinor, s.Currency, lang));
                Entries.Add(new TransactionListItem(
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
                    CanVoid: entry.Status == EntryStatus.Posted));
            }

            TotalCountText = Entries.Count.ToString(CultureInfo.InvariantCulture);
            TotalVolumeText = _privacyMask.Apply(LocaleFormatter.FormatMoney(totalVnd, "VND", lang));

            if (Entries.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(SearchQuery))
                {
                    IsFilteredEmpty = true;
                }
                else
                {
                    IsEmpty = true;
                }
            }
            else
            {
                IsPopulated = true;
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

        var lines = new List<JournalLineInput>
        {
            new(toAccountId, null, LineDirection.Debit, amountMinor, currency, amountMinor, "1", description),
            new(fromAccountId, null, LineDirection.Credit, amountMinor, currency, amountMinor, "1", description)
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

        foreach (var line in linesRes.Value)
        {
            var accName = accLookup.TryGetValue(line.AccountId, out var n) ? n : line.AccountId;
            var dirLabel = line.Direction == LineDirection.Debit ? "DR" : "CR";
            var amt = LocaleFormatter.FormatMoney(line.AmountMinor, line.Currency, lang, masked);
            SelectedEntryLines.Add(new TransactionLineDisplay(accName, dirLabel, amt, line.Memo ?? string.Empty));
        }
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
        HasStatusNotice = true;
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
