using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record DebtDisplayItem(
    string AccountId,
    string AccountName,
    string FormattedBalance,
    string FormattedLimit,
    string AprText,
    string DatesSummary,
    string InstallmentText,
    string Currency,
    long RawBalanceMinor,
    long RawLimitMinor,
    decimal RawAprPercent,
    long RawMinPaymentMinor,
    int RawStatementDay,
    int RawDueDay,
    int RawTotalInstallments,
    int RawPaidInstallments);

public sealed partial class DebtsViewModel : ObservableObject, IDisposable
{
    private readonly IDebtService _debtService;
    private readonly IAccountService _accountService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;
    private readonly ToastNotificationService _toast;
    private bool _hasLoadedOnce;
    private bool _disposed;

    public BatchObservableCollection<DebtDisplayItem> Debts { get; } = [];
    public BatchObservableCollection<AccountSummary> AllAccounts { get; } = [];
    public BatchObservableCollection<AccountSummary> PaymentAccounts { get; } = [];

    [ObservableProperty] public partial string BaseCurrency { get; set; } = "VND";
    [ObservableProperty] public partial long ExtraMonthlyPaymentMinor { get; set; } = 1_000_000;
    [ObservableProperty] public partial string TotalDebtText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string TotalMinPaymentText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string SnowballSummaryText { get; set; } = "—";
    [ObservableProperty] public partial string AvalancheSummaryText { get; set; } = "—";
    [ObservableProperty] public partial string InterestSavingsText { get; set; } = "0 ₫";
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;

    public DebtsViewModel(
        IDebtService debtService,
        IAccountService accountService,
        IVaultService vaultService,
        LocalizationService loc,
        PrivacyMaskService privacyMask,
        ToastNotificationService toast)
    {
        _debtService = debtService;
        _accountService = accountService;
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
            var accRes = await _accountService.ListAccountsAsync(ActiveVaultId);
            if (accRes.IsSuccess && accRes.Value is not null)
            {
                PaymentAccounts.ReplaceAll(accRes.Value.Where(a => a.Account.Type == Domain.Enums.AccountType.Asset).ToList());
                AllAccounts.ReplaceAll(accRes.Value.Where(a =>
                    a.Account.Type == Domain.Enums.AccountType.Liability
                    || a.Account.SubType is Domain.Enums.AccountSubType.CreditCard or Domain.Enums.AccountSubType.Loan).ToList());
            }
            else
            {
                PaymentAccounts.Clear();
                AllAccounts.Clear();
            }

            var extra = Math.Max(0L, ExtraMonthlyPaymentMinor);
            var res = await _debtService.GetOverviewAsync(ActiveVaultId, extra);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to load debts.";
                HasError = true;
                return;
            }

            var ov = res.Value;
            if (!string.Equals(BaseCurrency, ov.BaseCurrency, StringComparison.OrdinalIgnoreCase))
            {
                BaseCurrency = ov.BaseCurrency;
                ExtraMonthlyPaymentMinor = string.Equals(ov.BaseCurrency, "USD", StringComparison.OrdinalIgnoreCase) ? 10_000 : 1_000_000;
            }
            var lang = _loc.CurrentLanguage;
            var masked = _privacyMask.IsMasked;
            string Fmt(long m, string? curr = null) => LocaleFormatter.FormatMoney(m, curr ?? ov.BaseCurrency, lang, masked);

            TotalDebtText = Fmt(ov.TotalDebtMinor);
            TotalMinPaymentText = Fmt(ov.TotalMinimumPaymentMinor);
            SnowballSummaryText = _loc.Format("Debts.PayoffSummary", "{0} tháng · Lãi {1}", ov.Comparison.Snowball.MonthsToPayoff, Fmt(ov.Comparison.Snowball.TotalInterestMinor));
            AvalancheSummaryText = _loc.Format("Debts.PayoffSummary", "{0} tháng · Lãi {1}", ov.Comparison.Avalanche.MonthsToPayoff, Fmt(ov.Comparison.Avalanche.TotalInterestMinor));
            InterestSavingsText = Fmt(Math.Max(0L, ov.Comparison.InterestSavedByAvalancheMinor));

            var revolvingLabel = _loc.GetString("Debts.RevolvingLabel", "Dư nợ quay vòng");
            var aprLabel = _loc.GetString("Debts.AprUnit", "%/năm");
            var nextDebts = new List<DebtDisplayItem>(ov.Debts.Count);
            foreach (var d in ov.Debts)
            {
                var inst = d.TotalInstallments > 0
                    ? _loc.Format("Debts.InstallmentProgress", "{0}/{1} kỳ", d.PaidInstallments, d.TotalInstallments)
                    : revolvingLabel;
                nextDebts.Add(new DebtDisplayItem(
                    d.AccountId,
                    d.AccountName,
                    Fmt(d.CurrentBalanceMinor, d.Currency),
                    d.CreditLimitMinor > 0 ? Fmt(d.CreditLimitMinor, d.Currency) : "—",
                    $"{d.AnnualInterestRatePercent:0.##}{aprLabel}",
                    _loc.Format("Debts.DatesSummary", "Sao kê {0} · Hạn {1}", d.NextStatementDate, d.NextDueDate),
                    inst,
                    d.Currency,
                    d.CurrentBalanceMinor,
                    d.CreditLimitMinor,
                    d.AnnualInterestRatePercent,
                    d.MinimumPaymentMinor,
                    d.StatementDay,
                    d.DueDay,
                    d.TotalInstallments,
                    d.PaidInstallments));
            }
            Debts.ReplaceAll(nextDebts);

            IsEmpty = Debts.Count == 0;
            _hasLoadedOnce = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<bool> RecordPaymentAsync(RecordDebtPaymentRequest req)
    {
        var res = await _debtService.RecordDebtPaymentAsync(req);
        if (res.IsSuccess)
        {
            _toast.ShowSuccess(_loc.GetString("Debts.PayDialog.Title", "Đã ghi nhận thanh toán nợ."));
            await LoadAsync();
            return true;
        }
        ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
        ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to record debt payment.";
        _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        return false;
    }

    public async Task SaveProfileAsync(UpsertDebtProfileRequest req)
    {
        var res = await _debtService.UpsertDebtProfileAsync(req);
        if (res.IsSuccess)
        {
            _toast.ShowSuccess(_loc.GetString("Common.Save", "Đã lưu cấu hình nợ."));
            await LoadAsync();
        }
        else if (res.Error is { } err)
        {
            ErrorCode = err.Code;
            ErrorMessage = _loc.GetErrorMessage(err);
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }

    public async Task DeleteProfileAsync(string accountId)
    {
        var res = await _debtService.DeleteDebtProfileAsync(ActiveVaultId, accountId);
        if (res.IsSuccess)
        {
            _toast.ShowSuccess(_loc.GetString("Common.Delete", "Đã xóa cấu hình nợ."));
            await LoadAsync();
        }
        else
        {
            ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to delete debt profile.";
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
        }
    }
}
