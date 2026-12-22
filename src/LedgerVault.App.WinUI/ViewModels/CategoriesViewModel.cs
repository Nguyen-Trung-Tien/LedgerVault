using System.Collections.ObjectModel;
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
    string KindLabel,
    string EssentialLabel);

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

    public Controls.Shared.BatchObservableCollection<CategoryListItem> Categories { get; } = [];

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorCode { get; set; } = string.Empty;
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string FilterKind { get; set; } = "ALL";
    [ObservableProperty] public partial string StatusMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasStatusMessage { get; set; }
    [ObservableProperty] public partial string ExpenseCountText { get; set; } = "0";
    [ObservableProperty] public partial string IncomeCountText { get; set; } = "0";
    [ObservableProperty] public partial int CurrentPage { get; set; } = 1;
    [ObservableProperty] public partial int PageSize { get; set; } = 20;
    [ObservableProperty] public partial int TotalFilteredCount { get; set; }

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

    partial void OnSearchQueryChanged(string value)
    {
        CurrentPage = 1;
        ApplyFilter();
    }

    partial void OnFilterKindChanged(string value)
    {
        CurrentPage = 1;
        ApplyFilter();
    }

    public void SetPage(int page)
    {
        CurrentPage = Math.Max(1, page);
        ApplyFilter();
    }

    public void SetPageSize(int pageSize)
    {
        PageSize = Math.Max(1, pageSize);
        CurrentPage = 1;
        ApplyFilter();
    }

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
            ApplyFilter();
        }
    }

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
            ExpenseCountText = _allCategories.Count(c => c.Kind == CategoryKind.Expense).ToString();
            IncomeCountText = _allCategories.Count(c => c.Kind == CategoryKind.Income).ToString();
            ApplyFilter();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void ApplyFilter()
    {
        var query = SearchQuery?.Trim() ?? string.Empty;
        var filtered = _allCategories.Where(c =>
        {
            if (FilterKind == "EXPENSE" && c.Kind != CategoryKind.Expense) return false;
            if (FilterKind == "INCOME" && c.Kind != CategoryKind.Income) return false;
            if (!string.IsNullOrEmpty(query) && !c.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }).ToList();

        var items = new List<CategoryListItem>(filtered.Count);
        foreach (var c in filtered)
        {
            var glyph = MapIconGlyph(c.IconKey, c.Kind);
            var kindLabel = c.Kind == CategoryKind.Income
                ? _loc.GetString("Common.Income", "Thu nhập")
                : _loc.GetString("Common.Expense", "Chi tiêu");
            var essLabel = c.IsEssential ? _loc.GetString("Categories.Essential", "Thiết yếu") : string.Empty;

            items.Add(new CategoryListItem(c, c.Id, c.Name, c.Kind, c.IsEssential, glyph, kindLabel, essLabel));
        }

        TotalFilteredCount = items.Count;
        var pageItems = Controls.Shared.PaginationBar.Slice(items, CurrentPage, PageSize, out var clampedPage, out _);
        if (CurrentPage != clampedPage)
        {
            CurrentPage = clampedPage;
        }
        Categories.ReplaceAll(pageItems);
        IsEmpty = items.Count == 0;
    }

    public async Task<bool> CreateAsync(string name, CategoryKind kind, bool isEssential, string? iconKey)
    {
        HasError = false;
        var res = await _categoryService.CreateCategoryAsync(ActiveVaultId, name, kind, isEssential, iconKey);
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        StatusMessage = _loc.GetString("Categories.CreatedSuccess", "Đã tạo danh mục mới.");
        HasStatusMessage = false;
        _toast.ShowSuccess(StatusMessage, name);
        await LoadAsync();
        return true;
    }

    public async Task<bool> UpdateAsync(string id, string name, CategoryKind kind, bool isEssential, string? iconKey)
    {
        HasError = false;
        var res = await _categoryService.UpdateCategoryAsync(ActiveVaultId, id, name, kind, isEssential, iconKey);
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        StatusMessage = _loc.GetString("Categories.UpdatedSuccess", "Đã cập nhật danh mục.");
        HasStatusMessage = false;
        _toast.ShowSuccess(StatusMessage, name);
        await LoadAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(string id)
    {
        HasError = false;
        var res = await _categoryService.DeleteCategoryAsync(ActiveVaultId, id);
        if (!res.IsSuccess)
        {
            ShowError(res.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            return false;
        }

        StatusMessage = _loc.GetString("Categories.DeletedSuccess", "Đã xóa danh mục.");
        HasStatusMessage = false;
        _toast.ShowSuccess(StatusMessage);
        await LoadAsync();
        return true;
    }

    private void ShowError(AppError err)
    {
        ErrorCode = err.Code;
        ErrorMessage = _loc.GetErrorMessage(err);
        HasError = false;
        _toast.ShowError(ErrorCode, ErrorMessage);
    }

    private static string MapIconGlyph(string? key, CategoryKind kind) => key switch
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
