using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Shared;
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
    string IconGlyph,
    string LiquidBadgeText,
    string ArchivedBadgeText,
    string ArchiveActionLabel,
    string EditTooltip);

public sealed record AccountOption<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class AccountsViewModel : ObservableObject, IDisposable
{
    private readonly IAccountService _accountService;
    private readonly IVaultService _vaultService;
    private readonly IFxRateService _fxRateService;
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;
    private CancellationTokenSource? _cts;
    private string? _bootstrappedVaultId;
    private bool _disposed;

    public string BaseCurrency { get; private set; } = "VND";

    public BatchObservableCollection<AccountListItem> Accounts { get; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool IsPopulated { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial bool HasPartialNotice { get; set; }
    [ObservableProperty] public partial string PartialNoticeText { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IncludeArchived { get; set; }
    [ObservableProperty] public partial string TotalAssetsText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string TotalLiabilitiesText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string AccountCountText { get; set; } = "0";
    [ObservableProperty] public partial string StatusNoticeText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasStatusNotice { get; set; }

    public AppError? LastError { get; private set; }

    public event EventHandler<AppError>? ErrorOccurred;

    public AccountsViewModel(
        IAccountService accountService,
        IVaultService vaultService,
        IFxRateService fxRateService,
        IDatabaseBootstrapper bootstrapper,
        LocalizationService loc,
        PrivacyMaskService privacyMask)
    {
        _accountService = accountService;
        _vaultService = vaultService;
        _fxRateService = fxRateService;
        _bootstrapper = bootstrapper;
        _loc = loc;
        _privacyMask = privacyMask;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        _privacyMask.MaskChanged += OnMaskChanged;
    }

    private void OnMaskChanged(object? sender, bool isMasked) =>
        UiThread.Run(() => { if (!_disposed) _ = LoadAsync(); });

    private string ActiveVaultId =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    private void OnActiveVaultChanged(object? sender, string vaultId) =>
        UiThread.Run(() =>
        {
            if (!_disposed)
            {
                _bootstrappedVaultId = null;
                _ = LoadAsync();
            }
        });

    private void OnLanguageChanged(object? sender, string lang) =>
        UiThread.Run(() => { if (!_disposed) _ = LoadAsync(); });

    partial void OnIncludeArchivedChanged(bool value)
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

        if (!IsPopulated && Accounts.Count == 0)
        {
            IsLoading = true;
            IsEmpty = false;
            IsPopulated = false;
        }
        HasPartialNotice = false;
        PartialNoticeText = string.Empty;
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

            var res = await _accountService.ListAccountsAsync(vaultId, IncludeArchived, ct);
            if (!res.IsSuccess || res.Value is null)
            {
                ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                return;
            }

            var lang = _loc.CurrentLanguage;
            var vaultsRes = await _vaultService.ListVaultsAsync(ct);
            var activeVault = vaultsRes.IsSuccess && vaultsRes.Value is not null
                ? vaultsRes.Value.FirstOrDefault(v => string.Equals(v.Id, vaultId, StringComparison.Ordinal))
                : null;
            BaseCurrency = string.IsNullOrWhiteSpace(activeVault?.BaseCurrency) ? "VND" : activeVault.BaseCurrency;

            var nextAccounts = new List<AccountListItem>(res.Value.Count);

            long totalAssetsBase = 0;
            long totalLiabilitiesBase = 0;
            var hasUnconvertedForeign = false;
            var hasArchived = false;

            var liquidBadge = _loc.GetString("Accounts.BadgeLiquid", "LIQUID");
            var archivedBadge = _loc.GetString("Accounts.BadgeArchived", "ARCHIVED");
            var archiveLabel = _loc.GetString("Accounts.Archive", "Archive");
            var restoreLabel = _loc.GetString("Accounts.Unarchive", "Restore");
            var editTooltip = _loc.GetString("Accounts.Edit", "Edit");

            foreach (var summary in res.Value)
            {
                var a = summary.Account;
                // Hide internal system offset accounts (INCOME/EXPENSE) from the user wallet grid.
                if (a.Type is not (AccountType.Asset or AccountType.Liability))
                {
                    continue;
                }

                if (a.IsArchived)
                {
                    hasArchived = true;
                }
                else
                {
                    long amountInBase;
                    if (string.Equals(a.Currency, BaseCurrency, StringComparison.OrdinalIgnoreCase))
                    {
                        amountInBase = summary.CurrentBalanceMinor;
                    }
                    else
                    {
                        var convRes = await _fxRateService.ConvertToBaseAsync(vaultId, summary.CurrentBalanceMinor, a.Currency, null, ct);
                        if (convRes.IsSuccess && convRes.Value is not null)
                        {
                            amountInBase = convRes.Value.BaseAmountMinor;
                        }
                        else
                        {
                            amountInBase = 0;
                            hasUnconvertedForeign = true;
                        }
                    }

                    if (a.Type == AccountType.Asset)
                    {
                        totalAssetsBase += amountInBase;
                    }
                    else if (a.Type == AccountType.Liability)
                    {
                        totalLiabilitiesBase += amountInBase;
                    }
                }

                nextAccounts.Add(new AccountListItem(
                    Id: a.Id,
                    Name: a.Name,
                    Type: a.Type,
                    SubType: a.SubType,
                    Currency: a.Currency,
                    IsLiquid: a.IsLiquid,
                    IsArchived: a.IsArchived,
                    Version: a.Version,
                    BalanceMinor: summary.CurrentBalanceMinor,
                    FormattedBalance: _privacyMask.Apply(LocaleFormatter.FormatMoney(summary.CurrentBalanceMinor, a.Currency, lang)),
                    TypeLabel: GetTypeLabel(a.Type),
                    SubTypeLabel: GetSubTypeLabel(a.SubType),
                    IconGlyph: GetSubTypeGlyph(a.SubType),
                    LiquidBadgeText: liquidBadge,
                    ArchivedBadgeText: archivedBadge,
                    ArchiveActionLabel: a.IsArchived ? restoreLabel : archiveLabel,
                    EditTooltip: editTooltip));
            }

            Accounts.ReplaceAll(nextAccounts);

            TotalAssetsText = _privacyMask.Apply(LocaleFormatter.FormatMoney(totalAssetsBase, BaseCurrency, lang));
            TotalLiabilitiesText = _privacyMask.Apply(LocaleFormatter.FormatMoney(totalLiabilitiesBase, BaseCurrency, lang));
            AccountCountText = Accounts.Count.ToString(CultureInfo.InvariantCulture);

            if (Accounts.Count == 0)
            {
                IsEmpty = true;
                IsPopulated = false;
            }
            else
            {
                IsEmpty = false;
                IsPopulated = true;
            }

            var notices = new List<string>();
            if (hasUnconvertedForeign)
            {
                notices.Add(_loc.GetString("Accounts.PartialUsdNotice",
                    "Foreign-currency accounts without a configured FX rate are excluded from totals."));
            }

            if (IncludeArchived && hasArchived)
            {
                notices.Add(_loc.GetString("Accounts.PartialArchivedNotice",
                    "Showing archived accounts alongside active wallets."));
            }

            if (notices.Count > 0)
            {
                PartialNoticeText = string.Join(" ", notices);
                HasPartialNotice = true;
            }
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
        ClearStatusNotice();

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
        ShowStatusNotice(string.Format(
            CultureInfo.CurrentCulture,
            _loc.GetString("Accounts.CreatedSuccess", "Account \"{0}\" created."),
            name.Trim()));
        return res;
    }

    public async Task<Result<AccountSummary>> UpdateAccountAsync(
        AccountListItem item,
        string newName,
        AccountSubType newSubType,
        bool isLiquid)
    {
        ClearError();
        ClearStatusNotice();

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
        ShowStatusNotice(string.Format(
            CultureInfo.CurrentCulture,
            _loc.GetString("Accounts.UpdatedSuccess", "Account \"{0}\" updated."),
            newName.Trim()));
        return res;
    }

    public async Task<bool> ToggleArchiveAsync(AccountListItem item)
    {
        ClearError();
        ClearStatusNotice();

        var targetArchived = !item.IsArchived;
        var res = await _accountService.SetArchivedAsync(
            ActiveVaultId,
            item.Id,
            targetArchived,
            item.Version);

        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        await LoadAsync();
        var key = targetArchived ? "Accounts.ArchivedSuccess" : "Accounts.RestoredSuccess";
        var fallback = targetArchived ? "Account \"{0}\" archived." : "Account \"{0}\" restored.";
        ShowStatusNotice(string.Format(CultureInfo.CurrentCulture, _loc.GetString(key, fallback), item.Name));
        return true;
    }

    public async Task<string?> DeleteAccountAsync(AccountListItem item)
    {
        ClearError();
        ClearStatusNotice();

        var res = await _accountService.DeleteAccountAsync(
            ActiveVaultId,
            item.Id,
            item.Version);

        if (!res.IsSuccess)
        {
            var err = res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected);
            if (string.Equals(err.Code, ErrorCodes.LedgerAccountHasEntries, StringComparison.Ordinal)
                || string.Equals(err.I18nKey, "Accounts.Error.InUse", StringComparison.Ordinal))
            {
                return err.Code;
            }

            ShowError(err);
            return err.Code;
        }

        await LoadAsync();
        ShowStatusNotice(string.Format(
            CultureInfo.CurrentCulture,
            _loc.GetString("Accounts.DeletedSuccess", "Đã xóa tài khoản \"{0}\"."),
            item.Name));
        return null;
    }

    public string GetTypeLabel(AccountType type) => type switch
    {
        AccountType.Asset => _loc.GetString("Accounts.Type.Asset", "Asset"),
        AccountType.Liability => _loc.GetString("Accounts.Type.Liability", "Liability"),
        AccountType.Equity => _loc.GetString("Accounts.Type.Equity", "Equity"),
        AccountType.Income => _loc.GetString("Accounts.Type.Income", "Income"),
        AccountType.Expense => _loc.GetString("Accounts.Type.Expense", "Expense"),
        _ => _loc.GetString("Accounts.Type.Asset", "Asset")
    };

    public string GetSubTypeLabel(AccountSubType subType) => subType switch
    {
        AccountSubType.Cash => _loc.GetString("Accounts.SubType.Cash", "Cash"),
        AccountSubType.Bank => _loc.GetString("Accounts.SubType.Bank", "Bank"),
        AccountSubType.CreditCard => _loc.GetString("Accounts.SubType.CreditCard", "Credit Card"),
        AccountSubType.Savings => _loc.GetString("Accounts.SubType.Savings", "Savings"),
        AccountSubType.Investment => _loc.GetString("Accounts.SubType.Investment", "Investment"),
        AccountSubType.Gold => _loc.GetString("Accounts.SubType.Gold", "Gold"),
        AccountSubType.Loan => _loc.GetString("Accounts.SubType.Loan", "Loan"),
        _ => _loc.GetString("Accounts.SubType.Bank", "Bank")
    };

    public static string GetSubTypeGlyph(AccountSubType subType) => subType switch
    {
        AccountSubType.Cash => "\uE8C7",       // Wallet / Banknote
        AccountSubType.Bank => "\uE825",       // Bank building
        AccountSubType.CreditCard => "\uE8C7", // Payment card
        AccountSubType.Savings => "\uE82D",    // Piggy/Vault safe
        AccountSubType.Investment => "\uE9D9", // Market chart
        AccountSubType.Gold => "\uE734",       // Gold star/asset
        AccountSubType.Loan => "\uE8EF",       // Receipt / Obligation
        _ => "\uE8C7"
    };

    /// <summary>
    /// Parses opening balance using decimal arithmetic (zero float/double).
    /// VND accepts whole units; USD accepts up to 2 decimal places converted to cents.
    /// </summary>
    public static bool TryParseOpeningBalanceMinor(string? input, string currency, out long minorUnits)
    {
        minorUnits = 0;
        if (string.IsNullOrWhiteSpace(input))
        {
            return true;
        }

        var normalized = input.Trim().Replace(" ", string.Empty).Replace("_", string.Empty);
        if (normalized.StartsWith('-'))
        {
            return false;
        }

        if (string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase))
        {
            // Support either "." or "," as decimal separator when no grouping conflicts occur.
            var usdText = normalized.Replace(",", ".");
            if (!decimal.TryParse(usdText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var usdAmount))
            {
                return false;
            }

            if (usdAmount < 0)
            {
                return false;
            }

            var cents = decimal.Round(usdAmount * 100m, 0, MidpointRounding.AwayFromZero);
            if (cents > long.MaxValue)
            {
                return false;
            }

            minorUnits = (long)cents;
            return true;
        }

        // VND: strip common thousand separators (., ,) and require digits only.
        var vndDigits = normalized.Replace(".", string.Empty).Replace(",", string.Empty);
        if (string.IsNullOrEmpty(vndDigits) || !vndDigits.All(char.IsAsciiDigit))
        {
            return false;
        }

        if (!long.TryParse(vndDigits, NumberStyles.None, CultureInfo.InvariantCulture, out var vndAmount))
        {
            return false;
        }

        minorUnits = vndAmount;
        return true;
    }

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
        HasStatusNotice = false;
        if (App.Services.GetService(typeof(ToastNotificationService)) is ToastNotificationService toast)
        {
            toast.ShowSuccess(message);
        }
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
