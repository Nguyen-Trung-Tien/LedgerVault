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

    private static readonly (string Key, string FallbackVi, string FallbackEn)[] IconOptions =
    [
        ("Food", "Ăn uống", "Food & Dining"),
        ("Home", "Nhà ở", "Housing"),
        ("Car", "Di chuyển", "Transport"),
        ("HeartPulse", "Y tế", "Health"),
        ("Education", "Giáo dục", "Education"),
        ("People", "Gia đình", "Family"),
        ("ShoppingBag", "Mua sắm", "Shopping"),
        ("Games", "Giải trí", "Entertainment"),
        ("CalendarReply", "Định kỳ", "Recurring"),
        ("Money", "Tiền lương", "Salary"),
        ("Trophy", "Thưởng", "Bonus"),
        ("Work", "Công việc", "Work"),
        ("Market", "Đầu tư", "Investment")
    ];

    public CategoriesPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<CategoriesViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void OnFocusSearchShortcut() => SearchBox.Focus(FocusState.Programmatic);
    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();
    public void OnQuickNewShortcut() => OnAddCategoryClick(this, new RoutedEventArgs());

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        ApplyLocalizedText();
        await ViewModel.LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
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
        EssentialCountCard.Label = _loc.GetString("Categories.EssentialCount", "DANH MỤC THIẾT YẾU");
        IncomeCountCard.Label = _loc.GetString("Categories.IncomeCount", "DANH MỤC THU");

        ExpenseSectionHeading.Text = _loc.GetString("Categories.ExpenseSection", "Danh mục Chi tiêu");
        IncomeSectionHeading.Text = _loc.GetString("Categories.IncomeSection", "Danh mục Thu nhập");
        ExpenseEmptyHint.Text = _loc.GetString("Categories.EmptyColumn", "Không có danh mục phù hợp.");
        IncomeEmptyHint.Text = _loc.GetString("Categories.EmptyColumn", "Không có danh mục phù hợp.");

        StatePresenter.EmptyTitle = _loc.GetString("Categories.EmptyTitle", "Chưa có danh mục nào");
        StatePresenter.EmptyDescription = _loc.GetString("Categories.EmptyDesc", "Tạo danh mục Thu nhập và Chi tiêu để phân loại giao dịch và ngân sách.");
        StatePresenter.EmptyActionText = _loc.GetString("Categories.AddButton", "Thêm danh mục");

        ModeFilterBar.SetOptions(
        [
            new("ALL", _loc.GetString("Common.All", "Tất cả")),
            new("ESSENTIAL", _loc.GetString("Categories.FilterEssential", "Chỉ thiết yếu"))
        ], ViewModel.FilterMode);
    }

    private void OnModeFilterChanged(object? sender, string key) => ViewModel.FilterMode = key;
    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();

    private async void OnAddCategoryClick(object sender, RoutedEventArgs e) => await ShowCategoryDialogAsync(null, CategoryKind.Expense);
    private async void OnAddExpenseClick(object sender, RoutedEventArgs e) => await ShowCategoryDialogAsync(null, CategoryKind.Expense);
    private async void OnAddIncomeClick(object sender, RoutedEventArgs e) => await ShowCategoryDialogAsync(null, CategoryKind.Income);

    private async void OnEditCategoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CategoryListItem item })
        {
            await ShowCategoryDialogAsync(item, item.Kind);
        }
    }

    private async void OnToggleEssentialClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CategoryListItem item })
        {
            await ViewModel.ToggleEssentialAsync(item);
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

    private async Task ShowCategoryDialogAsync(CategoryListItem? existing, CategoryKind defaultKind)
    {
        var isEn = string.Equals(_loc.CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);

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
        kindCombo.SelectedIndex = (existing?.Kind ?? defaultKind) == CategoryKind.Income ? 1 : 0;

        var iconCombo = new ComboBox
        {
            Header = _loc.GetString("Categories.IconField", "Biểu tượng"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        foreach (var opt in IconOptions)
        {
            iconCombo.Items.Add(new ComboBoxItem { Content = isEn ? opt.FallbackEn : opt.FallbackVi, Tag = opt.Key });
        }
        var iconIdx = existing?.Entity.IconKey is not null
            ? Array.FindIndex(IconOptions, o => string.Equals(o.Key, existing.Entity.IconKey, StringComparison.OrdinalIgnoreCase))
            : 0;
        iconCombo.SelectedIndex = iconIdx >= 0 ? iconIdx : 0;

        var parentCombo = new ComboBox
        {
            Header = _loc.GetString("Categories.ParentField", "Danh mục cha (tùy chọn)"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        void PopulateParents(CategoryKind selectedKind)
        {
            parentCombo.Items.Clear();
            parentCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Categories.NoParent", "— Không có (Danh mục gốc) —"), Tag = string.Empty });
            var selectedIdx = 0;
            foreach (var c in ViewModel.AllCategories.Where(x => x.Kind == selectedKind && x.ParentId is null && !string.Equals(x.Id, existing?.Id, StringComparison.Ordinal)))
            {
                parentCombo.Items.Add(new ComboBoxItem { Content = c.Name, Tag = c.Id });
                if (string.Equals(c.Id, existing?.Entity.ParentId, StringComparison.Ordinal))
                {
                    selectedIdx = parentCombo.Items.Count - 1;
                }
            }
            parentCombo.SelectedIndex = selectedIdx;
        }
        PopulateParents(existing?.Kind ?? defaultKind);

        var essentialToggle = new ToggleSwitch
        {
            Header = _loc.GetString("Categories.Essential", "Chi tiêu thiết yếu"),
            IsOn = existing?.IsEssential ?? false,
            Visibility = (existing?.Kind ?? defaultKind) == CategoryKind.Expense ? Visibility.Visible : Visibility.Collapsed
        };

        kindCombo.SelectionChanged += (_, _) =>
        {
            var isExpense = (kindCombo.SelectedItem as ComboBoxItem)?.Tag as string != "INCOME";
            essentialToggle.Visibility = isExpense ? Visibility.Visible : Visibility.Collapsed;
            if (!isExpense)
            {
                essentialToggle.IsOn = false;
            }
            PopulateParents(isExpense ? CategoryKind.Expense : CategoryKind.Income);
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 520, MaxWidth = 600 };
        panel.Children.Add(DialogService.CreateTwoColumnRow(nameBox, kindCombo));
        panel.Children.Add(DialogService.CreateTwoColumnRow(parentCombo, iconCombo));
        panel.Children.Add(essentialToggle);

        var dlg = new ContentDialog
        {
            Title = existing is null
                ? _loc.GetString("Categories.AddButton", "Thêm danh mục")
                : _loc.GetString("Categories.EditButton", "Sửa danh mục"),
            Content = DialogService.WrapInAdaptiveScroll(panel, XamlRoot),
            PrimaryButtonText = _loc.GetString("Common.Save", "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text),
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg, DialogSize.Medium);

        nameBox.TextChanged += (_, _) => dlg.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            var kind = (kindCombo.SelectedItem as ComboBoxItem)?.Tag as string == "INCOME"
                ? CategoryKind.Income
                : CategoryKind.Expense;
            var iconKey = (iconCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            var isEssential = kind == CategoryKind.Expense && essentialToggle.IsOn;

            var parentTag = (parentCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            var parentId = string.IsNullOrWhiteSpace(parentTag) ? null : parentTag;

            if (existing is null)
            {
                await ViewModel.CreateAsync(nameBox.Text.Trim(), kind, isEssential, iconKey, parentId);
            }
            else
            {
                await ViewModel.UpdateAsync(existing.Id, nameBox.Text.Trim(), kind, isEssential, iconKey, parentId);
            }
        }
    }
}
