using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class CategoriesPage : Page, IPageShortcutTarget
{
    public CategoriesViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;

    private static readonly (string Key, string Label)[] IconOptions =
    [
        ("Food", "Ăn uống"),
        ("Home", "Nhà ở"),
        ("Car", "Di chuyển"),
        ("HeartPulse", "Y tế"),
        ("Education", "Giáo dục"),
        ("People", "Gia đình"),
        ("ShoppingBag", "Mua sắm"),
        ("Games", "Giải trí"),
        ("CalendarReply", "Định kỳ"),
        ("Money", "Tiền lương"),
        ("Trophy", "Thưởng"),
        ("Work", "Công việc"),
        ("Market", "Đầu tư")
    ];

    public CategoriesPage()
    {
        ViewModel = App.Services.GetRequiredService<CategoriesViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loc.LanguageChanged += OnLanguageChanged;
    }

    public void OnFocusSearchShortcut() => SearchBox.Focus(FocusState.Programmatic);
    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();
    public void OnQuickNewShortcut() => OnAddCategoryClick(this, new RoutedEventArgs());

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizedText();
        await ViewModel.LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        _loc.LanguageChanged -= OnLanguageChanged;
        ViewModel.Dispose();
    }

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Categories.Title", "Quản lý Danh mục");
        PageShell.Subtitle = _loc.GetString("Categories.Subtitle", "Phân loại Thu nhập & Chi tiêu để theo dõi ngân sách và báo cáo chính xác.");
        SearchBox.PlaceholderText = _loc.GetString("Categories.SearchPlaceholder", "Tìm danh mục...");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Làm mới");
        AddCategoryText.Text = _loc.GetString("Categories.AddButton", "Thêm danh mục");
        ExpenseCountCard.Label = _loc.GetString("Categories.ExpenseCount", "DANH MỤC CHI");
        IncomeCountCard.Label = _loc.GetString("Categories.IncomeCount", "DANH MỤC THU");

        KindFilterBar.SetOptions(
        [
            new("ALL", _loc.GetString("Common.All", "Tất cả")),
            new("EXPENSE", _loc.GetString("Common.Expense", "Chi tiêu")),
            new("INCOME", _loc.GetString("Common.Income", "Thu nhập"))
        ], ViewModel.FilterKind);
    }

    private void OnKindFilterChanged(object? sender, string key) => ViewModel.FilterKind = key;
    private void OnPageChanged(object? sender, int page) => ViewModel.SetPage(page);
    private void OnPageSizeChanged(object? sender, int pageSize) => ViewModel.SetPageSize(pageSize);

    private async void OnAddCategoryClick(object sender, RoutedEventArgs e) => await ShowCategoryDialogAsync(existing: null);

    private async void OnEditCategoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CategoryListItem item })
        {
            await ShowCategoryDialogAsync(item);
        }
    }

    private async void OnDeleteCategoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CategoryListItem item }) return;

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Categories.DeleteTitle", "Xóa danh mục?"),
            string.Format(_loc.GetString("Categories.DeleteMessage", "Xóa danh mục \"{0}\"? Các danh mục đang có giao dịch hoặc ngân sách sẽ được bảo vệ."), item.Name),
            DialogVariant.Danger);
        if (ok)
        {
            await ViewModel.DeleteAsync(item.Id);
        }
    }

    private async Task ShowCategoryDialogAsync(CategoryListItem? existing)
    {
        var nameBox = new TextBox
        {
            Header = _loc.GetString("Categories.NameField", "Tên danh mục"),
            Text = existing?.Name ?? string.Empty
        };

        var kindCombo = new ComboBox
        {
            Header = _loc.GetString("Categories.KindField", "Loại danh mục"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        kindCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Common.Expense", "Chi tiêu"), Tag = "EXPENSE" });
        kindCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Common.Income", "Thu nhập"), Tag = "INCOME" });
        kindCombo.SelectedIndex = existing?.Kind == CategoryKind.Income ? 1 : 0;

        var iconCombo = new ComboBox
        {
            Header = _loc.GetString("Categories.IconField", "Biểu tượng"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        foreach (var opt in IconOptions)
        {
            iconCombo.Items.Add(new ComboBoxItem { Content = opt.Label, Tag = opt.Key });
        }
        var iconIdx = existing?.Entity.IconKey is not null
            ? Array.FindIndex(IconOptions, o => string.Equals(o.Key, existing.Entity.IconKey, StringComparison.OrdinalIgnoreCase))
            : 0;
        iconCombo.SelectedIndex = iconIdx >= 0 ? iconIdx : 0;

        var essentialToggle = new ToggleSwitch
        {
            Header = _loc.GetString("Categories.Essential", "Chi tiêu thiết yếu"),
            IsOn = existing?.IsEssential ?? false
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 320 };
        panel.Children.Add(nameBox);
        panel.Children.Add(kindCombo);
        panel.Children.Add(iconCombo);
        panel.Children.Add(essentialToggle);

        var dlg = new ContentDialog
        {
            Title = existing is null
                ? _loc.GetString("Categories.AddButton", "Thêm danh mục")
                : _loc.GetString("Categories.EditButton", "Sửa danh mục"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            var kind = (kindCombo.SelectedItem as ComboBoxItem)?.Tag as string == "INCOME"
                ? CategoryKind.Income
                : CategoryKind.Expense;
            var iconKey = (iconCombo.SelectedItem as ComboBoxItem)?.Tag as string;

            if (existing is null)
            {
                await ViewModel.CreateAsync(nameBox.Text.Trim(), kind, essentialToggle.IsOn, iconKey);
            }
            else
            {
                await ViewModel.UpdateAsync(existing.Id, nameBox.Text.Trim(), kind, essentialToggle.IsOn, iconKey);
            }
        }
    }
}
