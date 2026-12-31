using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed record CategoryListItem(
    Category Entity,
    string Id,
    string Name,
    CategoryKind Kind,
    bool IsEssential,
    string IconGlyph,
    string EssentialToggleLabel,
    bool ShowEssentialToggle);

public sealed partial class CategoriesViewModel : ObservableObject, IDisposable
{
    private readonly ICategoryService _categoryService;
    private readonly IVaultService _vaultService;
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly LocalizationService _loc;
    private readonly ToastNotificationService _toast;
    private List<Category> _allCategories = [];
    private string? _bootstrappedVaultId;
    private bool _disposed;
    private bool _hasLoadedOnce;

    public IReadOnlyList<Category> AllCategories => _allCategories;
    public Controls.Shared.BatchObservableCollection<CategoryListItem> ExpenseCategories { get; } = [];
    public Controls.Shared.BatchObservableCollection<CategoryListItem> IncomeCategories { get; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool IsExpenseEmpty { get; set; }
    [ObservableProperty] public partial bool IsIncomeEmpty { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string FilterMode { get; set; } = "ALL";
    [ObservableProperty] public partial string ExpenseCountText { get; set; } = "0";
    [ObservableProperty] public partial string EssentialCountText { get; set; } = "0";
    [ObservableProperty] public partial string IncomeCountText { get; set; } = "0";

    public CategoriesViewModel(
        ICategoryService categoryService,
        IVaultService vaultService,
        IDatabaseBootstrapper bootstrapper,
        LocalizationService loc,
        ToastNotificationService toast)
    {
        _categoryService = categoryService;
        _vaultService = vaultService;
        _bootstrapper = bootstrapper;
        _loc = loc;
        _toast = toast;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
        _loc.LanguageChanged += OnLanguageChanged;
    }

    private string ActiveVaultId =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    partial void OnSearchQueryChanged(string value) => ApplyFilter();
    partial void OnFilterModeChanged(string value) => ApplyFilter();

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
        UiThread.Run(() => { if (!_disposed) ApplyFilter(); });

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (_disposed) return;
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
                    ShowError(bootRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                    return;
                }
                _bootstrappedVaultId = vaultId;
            }

            var res = await _categoryService.ListCategoriesAsync(vaultId);
            if (!res.IsSuccess || res.Value is null)
            {
                ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
                return;
            }

            _hasLoadedOnce = true;
            _allCategories = res.Value.ToList();
            UpdateCounts();
            ApplyFilter();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void UpdateCounts()
    {
        var expenses = _allCategories.Where(c => c.Kind == CategoryKind.Expense).ToList();
        ExpenseCountText = expenses.Count.ToString();
        EssentialCountText = expenses.Count(c => c.IsEssential).ToString();
        IncomeCountText = _allCategories.Count(c => c.Kind == CategoryKind.Income).ToString();
    }

    public void ApplyFilter()
    {
        var query = SearchQuery?.Trim() ?? string.Empty;
        var essentialOnly = string.Equals(FilterMode, "ESSENTIAL", StringComparison.OrdinalIgnoreCase);
        var essLabel = _loc.GetString("Categories.Essential", "Thiết yếu");

        var expenses = new List<CategoryListItem>();
        var incomes = new List<CategoryListItem>();

        foreach (var c in _allCategories)
        {
            if (!string.IsNullOrEmpty(query) && !c.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (c.Kind == CategoryKind.Expense)
            {
                if (essentialOnly && !c.IsEssential)
                {
                    continue;
                }

                expenses.Add(new CategoryListItem(
                    c, c.Id, c.Name, c.Kind, c.IsEssential,
                    MapIconGlyph(c.IconKey, c.Kind), essLabel, ShowEssentialToggle: true));
            }
            else
            {
                if (essentialOnly)
                {
                    continue;
                }

                incomes.Add(new CategoryListItem(
                    c, c.Id, c.Name, c.Kind, c.IsEssential,
                    MapIconGlyph(c.IconKey, c.Kind), string.Empty, ShowEssentialToggle: false));
            }
        }

        ExpenseCategories.ReplaceAll(expenses);
        IncomeCategories.ReplaceAll(incomes);
        IsExpenseEmpty = expenses.Count == 0;
        IsIncomeEmpty = incomes.Count == 0;
        IsEmpty = _allCategories.Count == 0;
    }

    public async Task<bool> CreateAsync(string name, CategoryKind kind, bool isEssential, string? iconKey, string? parentId = null)
    {
        HasError = false;
        var res = await _categoryService.CreateCategoryAsync(ActiveVaultId, name, kind, isEssential, iconKey, parentId: parentId);
        if (!res.IsSuccess)
        {
            ShowActionError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        _toast.ShowSuccess(_loc.GetString("Categories.CreatedSuccess", "Đã tạo danh mục mới."), name);
        await LoadAsync();
        return true;
    }

    public async Task<bool> UpdateAsync(string id, string name, CategoryKind kind, bool isEssential, string? iconKey, string? parentId = null)
    {
        var res = await _categoryService.UpdateCategoryAsync(ActiveVaultId, id, name, kind, isEssential, iconKey, parentId: parentId);
        if (!res.IsSuccess)
        {
            ShowActionError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        _toast.ShowSuccess(_loc.GetString("Categories.UpdatedSuccess", "Đã cập nhật danh mục."), name);
        await LoadAsync();
        return true;
    }

    public async Task<bool> ToggleEssentialAsync(CategoryListItem item)
    {
        if (item.Kind != CategoryKind.Expense)
        {
            return false;
        }

        var nextVal = !item.IsEssential;
        var res = await _categoryService.UpdateCategoryAsync(
            ActiveVaultId, item.Id, item.Name, item.Kind, nextVal, item.Entity.IconKey, parentId: item.Entity.ParentId);
        if (!res.IsSuccess)
        {
            ShowActionError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        await LoadAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(string id)
    {
        var res = await _categoryService.DeleteCategoryAsync(ActiveVaultId, id);
        if (!res.IsSuccess)
        {
            ShowActionError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        _toast.ShowSuccess(_loc.GetString("Categories.DeletedSuccess", "Đã xóa danh mục."));
        await LoadAsync();
        return true;
    }

    private void ShowActionError(AppError err)
    {
        ErrorCode = err.Code;
        ErrorMessage = _loc.GetErrorMessage(err);
        _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
    }

    private void ShowError(AppError err)
    {
        ErrorCode = err.Code;
        ErrorMessage = _loc.GetErrorMessage(err);
        HasError = true;
        _toast.ShowError(_loc.GetString("Common.ErrorTitle", "Đã xảy ra lỗi"), ErrorMessage);
    }

    public static string MapIconGlyph(string? key, CategoryKind kind) => key switch
    {
        "Food" => "\uED56",
        "Home" => "\uE80F",
        "Car" => "\uE804",
        "HeartPulse" => "\uE95E",
        "Education" => "\uE7BE",
        "People" => "\uE716",
        "ShoppingBag" => "\uE7BF",
        "Games" => "\uE7FC",
        "CalendarReply" => "\uE823",
        "Money" => "\uE8C7",
        "Trophy" => "\uE734",
        "Work" => "\uE821",
        "Market" => "\uE9D9",
        _ => kind == CategoryKind.Income ? "\uE74A" : "\uE8EC"
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _vaultService.ActiveVaultChanged -= OnActiveVaultChanged;
        _loc.LanguageChanged -= OnLanguageChanged;
    }
}
