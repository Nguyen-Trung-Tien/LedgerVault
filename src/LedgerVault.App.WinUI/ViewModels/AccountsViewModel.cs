using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record AccountListItem(
    string Id,
    string Name,
    AccountType Type,
    AccountSubType SubType,
    string Currency,
    bool IsLiquid,
    bool IsArchived,
    int Version,
    long BalanceMinor,
    string FormattedBalance,
    string TypeLabel,
    string SubTypeLabel,
    string ArchiveActionLabel);

public sealed partial class AccountsViewModel : ObservableObject, IDisposable
{
    private readonly IAccountService _accountService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private CancellationTokenSource? _cts;

    public ObservableCollection<AccountListItem> Accounts { get; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IncludeArchived { get; set; }
    [ObservableProperty] public partial string TotalAssetsText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string TotalLiabilitiesText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string AccountCountText { get; set; } = "0";

    public AccountsViewModel(
        IAccountService accountService,
        IVaultService vaultService,
        LocalizationService loc)
    {
        _accountService = accountService;
        _vaultService = vaultService;
        _loc = loc;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
        _loc.LanguageChanged += OnLanguageChanged;
    }

    private string ActiveVaultId =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    private void OnActiveVaultChanged(object? sender, string vaultId)
    {
        _ = LoadAsync();
    }

    private void OnLanguageChanged(object? sender, string lang)
    {
        _ = LoadAsync();
    }

    partial void OnIncludeArchivedChanged(bool value)
    {
        _ = LoadAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        CancelPending();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        IsLoading = true;
        ClearError();
        try
        {
            var res = await _accountService.ListAccountsAsync(ActiveVaultId, IncludeArchived, ct);
            if (!res.IsSuccess || res.Value is null)
            {
                ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                return;
            }

            var lang = _loc.CurrentLanguage;
            Accounts.Clear();

            long totalAssetsVnd = 0;
            long totalLiabilitiesVnd = 0;

            foreach (var summary in res.Value)
            {
                var a = summary.Account;
                if (!a.IsArchived && string.Equals(a.Currency, "VND", StringComparison.OrdinalIgnoreCase))
                {
                    if (a.Type == AccountType.Asset)
                    {
                        totalAssetsVnd += summary.CurrentBalanceMinor;
                    }
                    else if (a.Type == AccountType.Liability)
                    {
                        totalLiabilitiesVnd += summary.CurrentBalanceMinor;
                    }
                }

                Accounts.Add(new AccountListItem(
                    Id: a.Id,
                    Name: a.Name,
                    Type: a.Type,
                    SubType: a.SubType,
                    Currency: a.Currency,
                    IsLiquid: a.IsLiquid,
                    IsArchived: a.IsArchived,
                    Version: a.Version,
                    BalanceMinor: summary.CurrentBalanceMinor,
                    FormattedBalance: LocaleFormatter.FormatMoney(summary.CurrentBalanceMinor, a.Currency, lang),
                    TypeLabel: FormatType(a.Type),
                    SubTypeLabel: FormatSubType(a.SubType),
                    ArchiveActionLabel: a.IsArchived
                        ? _loc.GetString("Accounts.Unarchive", "Restore")
                        : _loc.GetString("Accounts.Archive", "Archive")));
            }

            TotalAssetsText = LocaleFormatter.FormatMoney(totalAssetsVnd, "VND", lang);
            TotalLiabilitiesText = LocaleFormatter.FormatMoney(totalLiabilitiesVnd, "VND", lang);
            AccountCountText = Accounts.Count.ToString();
            IsEmpty = Accounts.Count == 0;
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly on navigation away.
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<Result<AccountSummary>> CreateAccountAsync(
        string name,
        AccountType type,
        AccountSubType subType,
        string currency,
        bool isLiquid,
        long openingBalanceMinor)
    {
        ClearError();
        var res = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            VaultId: ActiveVaultId,
            Name: name,
            Type: type,
            SubType: subType,
            Currency: currency,
            IsLiquid: isLiquid,
            OpeningBalanceMinor: openingBalanceMinor));

        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return res;
        }

        await LoadAsync();
        return res;
    }

    public async Task<Result<AccountSummary>> UpdateAccountAsync(
        AccountListItem item,
        string newName,
        AccountSubType newSubType,
        bool isLiquid)
    {
        ClearError();
        var res = await _accountService.UpdateAccountAsync(new UpdateAccountRequest(
            VaultId: ActiveVaultId,
            AccountId: item.Id,
            Name: newName,
            SubType: newSubType,
            IsLiquid: isLiquid,
            ExpectedVersion: item.Version));

        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return res;
        }

        await LoadAsync();
        return res;
    }

    public async Task ToggleArchiveAsync(AccountListItem item)
    {
        ClearError();
        var res = await _accountService.SetArchivedAsync(
            ActiveVaultId,
            item.Id,
            !item.IsArchived,
            item.Version);

        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return;
        }

        await LoadAsync();
    }

    private static string FormatType(AccountType type) => type switch
    {
        AccountType.Asset => "ASSET",
        AccountType.Liability => "LIABILITY",
        AccountType.Equity => "EQUITY",
        AccountType.Income => "INCOME",
        AccountType.Expense => "EXPENSE",
        _ => "ASSET"
    };

    private static string FormatSubType(AccountSubType subType) => subType switch
    {
        AccountSubType.Cash => "CASH",
        AccountSubType.Bank => "BANK",
        AccountSubType.CreditCard => "CREDIT CARD",
        AccountSubType.Savings => "SAVINGS",
        AccountSubType.Investment => "INVESTMENT",
        AccountSubType.Gold => "GOLD",
        AccountSubType.Loan => "LOAN",
        _ => "BANK"
    };

    private void ShowError(AppError error)
    {
        ErrorCode = error.Code;
        ErrorMessage = _loc.GetErrorMessage(error);
        HasError = true;
    }

    private void ClearError()
    {
        HasError = false;
        ErrorCode = string.Empty;
        ErrorMessage = string.Empty;
    }

    private void CancelPending()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        CancelPending();
        _vaultService.ActiveVaultChanged -= OnActiveVaultChanged;
        _loc.LanguageChanged -= OnLanguageChanged;
    }
}
