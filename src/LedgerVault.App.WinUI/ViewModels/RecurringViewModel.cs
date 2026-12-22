using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record RecurringDisplayItem(
    string RuleId,
    string Name,
    string FrequencyLabel,
    string NextDueDate,
    string DueBucket,
    string FormattedAmount,
    bool IsActive);

public sealed partial class RecurringViewModel : ObservableObject
{
    private readonly IRecurringService _recurringService;
    private readonly IAccountService _accountService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;

    public ObservableCollection<RecurringDisplayItem> Rules { get; } = [];
    public ObservableCollection<AccountSummary> Accounts { get; } = [];

    [ObservableProperty] public partial string MonthlyTotalText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string YearlyTotalText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string OverdueCountText { get; set; } = "0";
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasStatusMessage { get; set; }

    public RecurringViewModel(
        IRecurringService recurringService,
        IAccountService accountService,
        IVaultService vaultService,
        LocalizationService loc,
        PrivacyMaskService privacyMask)
    {
        _recurringService = recurringService;
        _accountService = accountService;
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
            var accRes = await _accountService.ListAccountsAsync(ActiveVaultId);
            Accounts.Clear();
            if (accRes.IsSuccess && accRes.Value is not null)
            {
                foreach (var a in accRes.Value) Accounts.Add(a);
            }

            var res = await _recurringService.GetSummaryAsync(ActiveVaultId);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to load recurring rules.";
                HasError = true;
                return;
            }

            var s = res.Value;
            var lang = _loc.CurrentLanguage;
            var masked = _privacyMask.IsMasked;

            MonthlyTotalText = LocaleFormatter.FormatMoney(s.AnnualizedMonthlyMinor, s.BaseCurrency, lang, masked);
            YearlyTotalText = LocaleFormatter.FormatMoney(s.AnnualizedYearlyMinor, s.BaseCurrency, lang, masked);
            OverdueCountText = (s.OverdueCount + s.DueSoonCount).ToString();

            Rules.Clear();
            foreach (var r in s.Rules)
            {
                Rules.Add(new RecurringDisplayItem(
                    r.Rule.Id,
                    r.Rule.Name,
                    $"{r.Rule.Frequency} (x{r.Rule.IntervalCount})",
                    r.Rule.NextDueDate,
                    r.DueBucket,
                    LocaleFormatter.FormatMoney(r.AmountMinor, r.Currency, lang, masked),
                    r.Rule.IsActive));
            }

            IsEmpty = Rules.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SaveRuleAsync(SaveRecurringRuleRequest request)
    {
        var res = await _recurringService.SaveRuleAsync(request);
        if (!res.IsSuccess)
        {
            ErrorCode = res.Error?.Code ?? "VALIDATION_REQUIRED";
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to save rule.";
            HasError = true;
            return;
        }

        StatusMessage = _loc.GetString("Recurring.Saved", "Recurring rule saved.");
        HasStatusMessage = true;
        await LoadAsync();
    }

    public async Task PostNowAsync(string ruleId)
    {
        var res = await _recurringService.PostOccurrenceAsync(ActiveVaultId, ruleId);
        if (!res.IsSuccess)
        {
            ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to post occurrence.";
            HasError = true;
            return;
        }

        StatusMessage = _loc.GetString("Recurring.Posted", "Recurring transaction posted to ledger.");
        HasStatusMessage = true;
        await LoadAsync();
    }

    public async Task SkipAsync(string ruleId)
    {
        var res = await _recurringService.SkipOccurrenceAsync(ActiveVaultId, ruleId);
        if (res.IsSuccess)
        {
            StatusMessage = _loc.GetString("Recurring.Skipped", "Skipped current occurrence.");
            HasStatusMessage = true;
            await LoadAsync();
        }
    }

    public async Task DeleteAsync(string ruleId)
    {
        await _recurringService.DeleteRuleAsync(ActiveVaultId, ruleId);
        await LoadAsync();
    }
}
