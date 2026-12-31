using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record ImportPreviewRowDisplay(
    string EntryDate,
    string Description,
    string? MatchedCategoryName,
    string FormattedAmount,
    string? ErrorReason);

public sealed partial class ImportWizardViewModel : ObservableObject, IDisposable
{
    private readonly IStatementImportService _importService;
    private readonly IAccountService _accountService;
    private readonly ICategoryService _categoryService;
    private readonly IVaultService _vaultService;
    private readonly IBackgroundTaskRunner _taskRunner;
    private readonly LocalizationService _loc;
    private readonly ToastNotificationService _toast;
    private ImportPreviewResult? _lastPreview;
    private readonly List<ImportPreviewRowDisplay> _allPreviewRows = [];

    public BatchObservableCollection<ImportPreviewRowDisplay> PreviewRows { get; } = [];
    public BatchObservableCollection<AutoRule> AutoRules { get; } = [];
    public BatchObservableCollection<ImportTemplateRecord> Templates { get; } = [];
    public BatchObservableCollection<AccountSummary> Accounts { get; } = [];
    public BatchObservableCollection<Category> Categories { get; } = [];

    [ObservableProperty] public partial int PreviewCurrentPage { get; set; } = 1;
    [ObservableProperty] public partial int PreviewPageSize { get; set; } = 20;
    [ObservableProperty] public partial int TotalPreviewCount { get; set; }

    [ObservableProperty] public partial string? SelectedTargetAccountId { get; set; }
    [ObservableProperty] public partial string SelectedTargetCurrency { get; set; } = "VND";
    [ObservableProperty] public partial string FilePath { get; set; } = string.Empty;
    [ObservableProperty] public partial string Delimiter { get; set; } = ",";
    [ObservableProperty] public partial string EncodingName { get; set; } = "utf-8";
    [ObservableProperty] public partial string DecimalSeparator { get; set; } = ".";
    [ObservableProperty] public partial int DateColumnIndex { get; set; }
    [ObservableProperty] public partial int DescriptionColumnIndex { get; set; } = 1;
    [ObservableProperty] public partial int AmountColumnIndex { get; set; } = 2;
    [ObservableProperty] public partial int SkipHeaderRows { get; set; } = 1;
    [ObservableProperty] public partial string SummaryText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPreview { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial int ProgressPercent { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasStatusMessage { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial bool IsFileLockedError { get; set; }

    public ImportWizardViewModel(
        IStatementImportService importService,
        IAccountService accountService,
        ICategoryService categoryService,
        IVaultService vaultService,
        IBackgroundTaskRunner taskRunner,
        LocalizationService loc,
        ToastNotificationService toast)
    {
        _importService = importService;
        _accountService = accountService;
        _categoryService = categoryService;
        _vaultService = vaultService;
        _taskRunner = taskRunner;
        _loc = loc;
        _toast = toast;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
    }

    private void OnActiveVaultChanged(object? sender, string vaultId) =>
        UiThread.Run(() =>
        {
            _lastPreview = null;
            _allPreviewRows.Clear();
            PreviewRows.Clear();
            HasPreview = false;
            TotalPreviewCount = 0;
            SummaryText = string.Empty;
            _ = LoadMetadataAsync();
        });

    public void Dispose()
    {
        _vaultService.ActiveVaultChanged -= OnActiveVaultChanged;
    }

    private string ActiveVaultId => string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    [RelayCommand]
    public async Task LoadMetadataAsync()
    {
        var accRes = await _accountService.ListAccountsAsync(ActiveVaultId);
        if (accRes.IsSuccess && accRes.Value is not null)
        {
            Accounts.ReplaceAll(accRes.Value);
        }
        else
        {
            Accounts.Clear();
        }

        var catRes = await _categoryService.ListCategoriesAsync(ActiveVaultId);
        if (catRes.IsSuccess && catRes.Value is not null)
        {
            Categories.ReplaceAll(catRes.Value);
        }
        else
        {
            Categories.Clear();
        }

        var rulesRes = await _importService.ListAutoRulesAsync(ActiveVaultId);
        if (rulesRes.IsSuccess && rulesRes.Value is not null)
        {
            AutoRules.ReplaceAll(rulesRes.Value);
        }
        else
        {
            AutoRules.Clear();
        }

        var tplRes = await _importService.ListImportTemplatesAsync(ActiveVaultId);
        if (tplRes.IsSuccess && tplRes.Value is not null)
        {
            Templates.ReplaceAll(tplRes.Value);
        }
        else
        {
            Templates.Clear();
        }
    }

    [RelayCommand]
    public async Task PreviewAsync()
    {
        HasError = false;
        IsFileLockedError = false;
        HasStatusMessage = false;
        IsBusy = true;
        try
        {
            var mapping = new CsvColumnMapping(
                Delimiter, DateColumnIndex, DescriptionColumnIndex, AmountColumnIndex, SkipHeaderRows, EncodingName, DecimalSeparator);
            var previewCurrency = string.IsNullOrWhiteSpace(SelectedTargetCurrency) ? "VND" : SelectedTargetCurrency;
            var res = await _importService.PreviewCsvAsync(
                ActiveVaultId,
                FilePath.Trim(),
                mapping,
                currency: previewCurrency,
                targetAccountId: SelectedTargetAccountId);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorCode = res.Error?.Code ?? "IMPORT_SCHEMA_INVALID";
                ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Preview failed.";
                IsFileLockedError = ErrorCode == "IO_FILE_LOCKED";
                HasError = true;
                _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
                return;
            }

            _lastPreview = res.Value;
            var lang = _loc.CurrentLanguage;
            _allPreviewRows.Clear();
            foreach (var row in res.Value.Rows)
            {
                var amtText = row.ErrorReason is not null
                    ? "—"
                    : (row.IsInflow ? "+" : "-") + LocaleFormatter.FormatMoney(row.AmountMinor, row.Currency, lang);
                var localizedErr = string.IsNullOrWhiteSpace(row.ErrorReason)
                    ? null
                    : _loc.GetString(row.ErrorReason, row.ErrorReason);
                _allPreviewRows.Add(new ImportPreviewRowDisplay(
                    row.EntryDate,
                    row.Description,
                    row.MatchedCategoryName,
                    amtText,
                    localizedErr));
            }
            TotalPreviewCount = _allPreviewRows.Count;
            PreviewCurrentPage = 1;
            RefreshPreviewPage();

            HasPreview = _allPreviewRows.Count > 0;
            SummaryText = _loc.Format("Import.SummaryText", "{0} dòng · {1} hợp lệ · {2} trùng · {3} lỗi", res.Value.TotalRows, res.Value.ValidRows, res.Value.DuplicateRows, res.Value.ErrorRows);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task CommitAsync(string targetAccountId, string offsetAccountId)
    {
        if (_lastPreview is null)
        {
            return;
        }

        HasError = false;
        IsBusy = true;
        ProgressPercent = 0;
        try
        {
            var progress = new Progress<TaskProgress>(p => ProgressPercent = p.Percent);
            var res = await _importService.CommitImportAsync(ActiveVaultId, targetAccountId, offsetAccountId, _lastPreview, progress);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorCode = res.Error?.Code ?? "INTERNAL_UNEXPECTED";
                ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Import failed.";
                HasError = true;
                _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
                return;
            }

            StatusMessage = _loc.Format("Import.CommitSuccess", "Đã nhập {0} giao dịch (bỏ qua {1} trùng, {2} lỗi).", res.Value.ImportedRows, res.Value.SkippedDuplicates, res.Value.ErrorRows);
            HasStatusMessage = true;
            _toast.ShowSuccess(StatusMessage);
            _lastPreview = null;
            _allPreviewRows.Clear();
            TotalPreviewCount = 0;
            PreviewCurrentPage = 1;
            PreviewRows.Clear();
            HasPreview = false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SetPreviewPage(int page)
    {
        PreviewCurrentPage = Math.Max(1, page);
        RefreshPreviewPage();
    }

    public void SetPreviewPageSize(int pageSize)
    {
        PreviewPageSize = Math.Max(1, pageSize);
        PreviewCurrentPage = 1;
        RefreshPreviewPage();
    }

    private void RefreshPreviewPage()
    {
        var pageItems = PaginationBar.Slice(_allPreviewRows, PreviewCurrentPage, PreviewPageSize, out var clampedPage, out _);
        PreviewCurrentPage = clampedPage;
        PreviewRows.ReplaceAll(pageItems);
    }

    [RelayCommand]
    public void CancelImport() => _taskRunner.Cancel($"import_{ActiveVaultId}");

    public async Task SaveRuleAsync(SaveAutoRuleRequest req)
    {
        var res = await _importService.SaveAutoRuleAsync(req);
        if (!res.IsSuccess)
        {
            ErrorCode = res.Error?.Code ?? "VALIDATION_REQUIRED";
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to save rule.";
            HasError = true;
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
            return;
        }

        await LoadMetadataAsync();
    }

    public async Task DeleteRuleAsync(string ruleId)
    {
        await _importService.DeleteAutoRuleAsync(ActiveVaultId, ruleId);
        await LoadMetadataAsync();
    }

    public async Task SaveTemplateAsync(string name, string dateFormat = "yyyy-MM-dd")
    {
        var mapping = new CsvColumnMapping(
            Delimiter, DateColumnIndex, DescriptionColumnIndex, AmountColumnIndex, SkipHeaderRows, EncodingName, DecimalSeparator);
        var res = await _importService.SaveImportTemplateAsync(
            new SaveImportTemplateRequest(ActiveVaultId, null, name, dateFormat, mapping));
        if (!res.IsSuccess)
        {
            ErrorCode = res.Error?.Code ?? "VALIDATION_REQUIRED";
            ErrorMessage = res.Error is { } e ? _loc.GetErrorMessage(e) : "Failed to save template.";
            HasError = true;
            _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
            return;
        }

        _toast.ShowSuccess(_loc.GetString("Import.SaveTemplate", "Đã lưu mẫu"), name);
        await LoadMetadataAsync();
    }

    public void ApplyTemplate(ImportTemplateRecord template)
    {
        Delimiter = template.ColumnMapping.Delimiter;
        EncodingName = template.ColumnMapping.EncodingName;
        DecimalSeparator = template.ColumnMapping.DecimalSeparator;
        DateColumnIndex = template.ColumnMapping.DateColumnIndex;
        DescriptionColumnIndex = template.ColumnMapping.DescriptionColumnIndex;
        AmountColumnIndex = template.ColumnMapping.AmountColumnIndex;
        SkipHeaderRows = template.ColumnMapping.SkipHeaderRows;
    }

    public async Task DeleteTemplateAsync(string templateId)
    {
        await _importService.DeleteImportTemplateAsync(ActiveVaultId, templateId);
        await LoadMetadataAsync();
    }
}
