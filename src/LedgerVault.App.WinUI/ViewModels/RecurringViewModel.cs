using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record RecurringDisplayItem(
    string RuleId,
    string Name,
    string FrequencyLabel,
    string NextDueDate,
    string DueBucket,
    string FormattedAmount,
    bool IsActive,
    string PostNowLabel,
    string SkipLabel,
    string DueBucketCode = "Active",
    RecurringFrequency Frequency = RecurringFrequency.Monthly,
    int IntervalCount = 1,
    int DayOfMonth = 1,
    int RemindDaysBefore = 3,
    long AmountMinor = 0,
    string Currency = "VND",
    string FromAccountId = "",
    string ToAccountId = "",
    string? CategoryId = null,
    string ToggleActiveGlyph = "\uE769",
    string ToggleActiveToolTip = "Tạm dừng");

public sealed partial class RecurringViewModel : ObservableObject, IDisposable
{
    private readonly IRecurringService _recurringService;
    private readonly IAccountService _accountService;
    private readonly IVaultService _vaultService;
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly LocalizationService _loc;
    private readonly PrivacyMaskService _privacyMask;
    private readonly ToastNotificationService _toast;
    private string? _bootstrappedVaultId;
    private bool _hasLoadedOnce;
    private bool _isMutating;
    private bool _disposed;
    private List<RecurringDisplayItem> _allRules = [];

    public IReadOnlyList<RecurringDisplayItem> AllRules => _allRules;
    public BatchObservableCollection<RecurringDisplayItem> Rules { get; } = [];
    public BatchObservableCollection<AccountSummary> Accounts { get; } = [];
    public BatchObservableCollection<Domain.Entities.Category> Categories { get; } = [];

    [ObservableProperty] public partial string MonthlyTotalText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string YearlyTotalText { get; set; } = "0 ₫";
    [ObservableProperty] public partial string OverdueCountText { get; set; } = "0";
    [ObservableProperty] public partial int CurrentPage { get; set; } = 1;
    [ObservableProperty] public partial int PageSize { get; set; } = 20;
    [ObservableProperty] public partial int TotalRulesCount { get; set; }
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
        IDatabaseBootstrapper bootstrapper,
        LocalizationService loc,
        PrivacyMaskService privacyMask,
        ToastNotificationService toast)
    {
        _recurringService = recurringService;
        _accountService = accountService;
        _vaultService = vaultService;
        _bootstrapper = bootstrapper;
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
                _bootstrappedVaultId = null;
                CurrentPage = 1;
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
            var vaultId = ActiveVaultId;
            if (!string.Equals(_bootstrappedVaultId, vaultId, StringComparison.Ordinal))
            {
                var bootRes = await _bootstrapper.BootstrapAsync(vaultId);
                if (!bootRes.IsSuccess)
                {
                    ErrorCode = bootRes.Error?.Code ?? "INTERNAL_UNEXPECTED";
                    ErrorMessage = bootRes.Error is { } be ? _loc.GetErrorMessage(be) : _loc.GetString("Error.Internal.Unexpected", "Không thể khởi tạo dữ liệu.");
                    HasError = true;
                    return;
                }
                _bootstrappedVaultId = vaultId;
            }

            var accRes = await _accountService.ListAccountsAsync(vaultId);
            if (accRes.IsSuccess && accRes.Value is not null)
            {
                Accounts.ReplaceAll(accRes.Value);
            }

            if (App.Services.GetService(typeof(ICategoryService)) is ICategoryService catSvc)
            {
                var catRes = await catSvc.ListCategoriesAsync(vaultId);
                if (catRes.IsSuccess && catRes.Value is not null)
                {
                    Categories.ReplaceAll(catRes.Value);
                }
            }

            var res = await _recurringService.GetSummaryAsync(vaultId);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : _loc.GetString("Error.Internal.Unexpected", "Không thể tải danh sách định kỳ.");
                HasError = true;
                return;
            }

            var s = res.Value;
            var lang = _loc.CurrentLanguage;
            var masked = _privacyMask.IsMasked;

            MonthlyTotalText = LocaleFormatter.FormatMoney(s.AnnualizedMonthlyMinor, s.BaseCurrency, lang, masked);
            YearlyTotalText = LocaleFormatter.FormatMoney(s.AnnualizedYearlyMinor, s.BaseCurrency, lang, masked);
            OverdueCountText = (s.OverdueCount + s.DueSoonCount).ToString();

            var items = new List<RecurringDisplayItem>(s.Rules.Count);
            foreach (var r in s.Rules)
            {
                var freqLabel = r.Rule.Frequency switch
                {
                    RecurringFrequency.Weekly => _loc.GetString("Recurring.Freq.Weekly", "Hằng tuần"),
                    RecurringFrequency.Quarterly => _loc.GetString("Recurring.Freq.Quarterly", "Hằng quý"),
                    RecurringFrequency.Yearly => _loc.GetString("Recurring.Freq.Yearly", "Hằng năm"),
                    _ => _loc.GetString("Recurring.Freq.Monthly", "Hằng tháng")
                };

                var bucketLabel = r.DueBucket switch
                {
                    "Overdue" => _loc.GetString("Recurring.Bucket.Overdue", "Quá hạn"),
                    "DueSoon" => _loc.GetString("Recurring.Bucket.DueSoon", "Sắp đến hạn"),
                    "Paused" => _loc.GetString("Recurring.Bucket.Paused", "Tạm dừng"),
                    _ => _loc.GetString("Recurring.Bucket.Active", "Đang hoạt động")
                };

                items.Add(new RecurringDisplayItem(
                    r.Rule.Id,
                    r.Rule.Name,
                    r.Rule.IntervalCount > 1 ? $"{freqLabel} (x{r.Rule.IntervalCount})" : freqLabel,
                    r.Rule.NextDueDate,
                    bucketLabel,
                    LocaleFormatter.FormatMoney(r.AmountMinor, r.Currency, lang, masked),
                    r.Rule.IsActive,
                    _loc.GetString("Recurring.PostNowBtn", "Ghi sổ"),
                    _loc.GetString("Recurring.SkipBtn", "Bỏ qua"),
                    r.DueBucket,
                    r.Rule.Frequency,
                    r.Rule.IntervalCount,
                    r.Rule.DayOfMonth,
                    r.Rule.RemindDaysBefore,
                    r.AmountMinor,
                    r.Currency,
                    r.FromAccountId,
                    r.ToAccountId,
                    r.CategoryId,
                    r.Rule.IsActive ? "\uE769" : "\uE768",
                    r.Rule.IsActive
                        ? _loc.GetString("Recurring.PauseBtn", "Tạm dừng")
                        : _loc.GetString("Recurring.ResumeBtn", "Tiếp tục")));
            }

            _allRules = items;
            ApplyPagination();
            IsEmpty = _allRules.Count == 0;
            _hasLoadedOnce = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<bool> ToggleActiveAsync(RecurringDisplayItem item)
    {
        return await SaveRuleAsync(new SaveRecurringRuleRequest(
            ActiveVaultId,
            item.RuleId,
            item.Name,
            item.Frequency,
            item.IntervalCount,
            item.DayOfMonth,
            item.NextDueDate,
            item.RemindDaysBefore,
            item.AmountMinor,
            item.Currency,
            item.FromAccountId,
            item.ToAccountId,
            item.CategoryId,
            !item.IsActive));
    }

    public void SetPage(int page)
    {
        CurrentPage = Math.Max(1, page);
        ApplyPagination();
    }

    public void SetPageSize(int pageSize)
    {
        PageSize = Math.Max(1, pageSize);
        CurrentPage = 1;
        ApplyPagination();
    }

    private void ApplyPagination()
    {
        TotalRulesCount = _allRules.Count;
        var pageItems = PaginationBar.Slice(_allRules, CurrentPage, PageSize, out var clampedPage, out _);
        if (CurrentPage != clampedPage)
        {
            CurrentPage = clampedPage;
        }
        Rules.ReplaceAll(pageItems);
    }

    public async Task<string?> EnsureExpenseOffsetAccountIdAsync(string currency)
    {
        var existing = Accounts.FirstOrDefault(a =>
            a.Account.Type == AccountType.Expense &&
            string.Equals(a.Account.Currency, currency, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing.Account.Id;
        }

        var createRes = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            VaultId: ActiveVaultId,
            Name: $"Chi tiêu ({currency})",
            Type: AccountType.Expense,
            SubType: AccountSubType.Cash,
            Currency: currency,
            IsLiquid: false,
            OpeningBalanceMinor: 0));

        if (createRes.IsSuccess && createRes.Value is not null)
        {
            Accounts.Add(createRes.Value);
            return createRes.Value.Account.Id;
        }

        return null;
    }

    public async Task<bool> SaveRuleAsync(SaveRecurringRuleRequest request)
    {
        var res = await _recurringService.SaveRuleAsync(request);
        if (!res.IsSuccess)
        {
            var errMsg = res.Error is { } e ? _loc.GetErrorMessage(e) : _loc.GetString("Error.Internal.Unexpected", "Không thể lưu lịch định kỳ.");
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), errMsg);
            return false;
        }

        _toast.ShowSuccess(_loc.GetString("Recurring.Saved", "Đã lưu lịch định kỳ."), request.Name);
        await LoadAsync();
        return true;
    }

    public async Task PostNowAsync(string ruleId)
    {
        if (_isMutating)
        {
            return;
        }

        _isMutating = true;
        try
        {
            var res = await _recurringService.PostOccurrenceAsync(ActiveVaultId, ruleId);
            if (!res.IsSuccess)
            {
                var errMsg = res.Error is { } e ? _loc.GetErrorMessage(e) : _loc.GetString("Error.Internal.Unexpected", "Không thể ghi sổ định kỳ.");
                _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), errMsg);
                return;
            }

            _toast.ShowSuccess(_loc.GetString("Recurring.Posted", "Đã ghi nhận giao dịch định kỳ vào sổ cái."));
            await LoadAsync();
        }
        finally
        {
            _isMutating = false;
        }
    }

    public async Task SkipAsync(string ruleId)
    {
        if (_isMutating)
        {
            return;
        }

        _isMutating = true;
        try
        {
            var res = await _recurringService.SkipOccurrenceAsync(ActiveVaultId, ruleId);
            if (!res.IsSuccess)
            {
                var errMsg = res.Error is { } e ? _loc.GetErrorMessage(e) : _loc.GetString("Error.Internal.Unexpected", "Không thể bỏ qua kỳ này.");
                _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), errMsg);
                return;
            }

            _toast.ShowInfo(_loc.GetString("Recurring.Skipped", "Đã bỏ qua kỳ hiện tại và chuyển sang kỳ kế tiếp."));
            await LoadAsync();
        }
        finally
        {
            _isMutating = false;
        }
    }

    public async Task DeleteAsync(string ruleId)
    {
        var res = await _recurringService.DeleteRuleAsync(ActiveVaultId, ruleId);
        if (!res.IsSuccess)
        {
            var errMsg = res.Error is { } e ? _loc.GetErrorMessage(e) : _loc.GetString("Error.Internal.Unexpected", "Không thể xóa lịch định kỳ.");
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), errMsg);
            return;
        }

        _toast.ShowSuccess(_loc.GetString("Recurring.Deleted", "Đã xóa lịch định kỳ."));
        await LoadAsync();
    }
}
