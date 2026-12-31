using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Controls.UI;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class BudgetsPage : Page, IPageShortcutTarget
{
    public BudgetsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ICategoryService _categoryService;
    private readonly IVaultService _vaultService;

    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();

    public BudgetsPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<BudgetsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _categoryService = App.Services.GetRequiredService<ICategoryService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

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

    private string ActiveVaultId =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Budgets", "Envelope Budgets & Burn Rate");
        PageShell.Subtitle = _loc.GetString("Budgets.Subtitle", "Monthly spending envelopes with daily burn rate projection and rollover.");
        RolloverBtnText.Text = _loc.GetString("Budgets.Rollover", "Rollover");
        AllocateBtnText.Text = _loc.GetString("Budgets.Allocate", "Set Envelope");
        AllocatedCard.Label = _loc.GetString("Budgets.Allocated", "ALLOCATED");
        SpentCard.Label = _loc.GetString("Budgets.Spent", "SPENT");
        RemainingCard.Label = _loc.GetString("Budgets.Remaining", "REMAINING");
        EnvelopesHeading.Text = _loc.GetString("Budgets.EnvelopesHeading", "Monthly Envelopes");
        UnallocatedHeading.Text = _loc.GetString("Budgets.UnallocatedHeading", "Unallocated Categories");
        EmptyEnvelopesView.Title = _loc.GetString("Budgets.EmptyTitle", "No envelopes set for this month");
        EmptyEnvelopesView.Description = _loc.GetString("Budgets.EmptyDesc", "Allocate a monthly limit to an expense category to track daily burn rate.");
        EmptyEnvelopesView.ActionText = _loc.GetString("Budgets.Allocate", "Set Envelope");
        ToolTipService.SetToolTip(MonthPickerButton, _loc.GetString("Budgets.PickMonthTooltip", "Chọn tháng/năm trên lịch"));
    }

    private async void OnBudgetCalendarDateSelected(CalendarView sender, CalendarViewSelectedDatesChangedEventArgs args)
    {
        if (args.AddedDates.Count == 0) return;
        var picked = DateOnly.FromDateTime(args.AddedDates[0].DateTime);
        BudgetMonthFlyout.Hide();
        await ViewModel.SetMonthAsync(picked);
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();

    private async void OnAllocateEnvelopeClick(object sender, RoutedEventArgs e)
    {
        await ShowAllocateDialogAsync(null);
    }

    private async void OnQuickAllocateCategoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Category cat })
        {
            await ShowAllocateDialogAsync(cat);
        }
    }

    private async void OnDeleteEnvelopeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: BudgetEnvelopeDisplayItem env })
        {
            return;
        }

        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Budgets.DeleteTitle", "Xóa phong bì ngân sách?"),
            string.Format(
                _loc.GetString("Budgets.DeleteMessage", "Xác nhận xóa hạn mức tháng {0} cho danh mục \"{1}\"? Các giao dịch đã ghi sổ vẫn được giữ nguyên."),
                ViewModel.MonthKey,
                env.CategoryName),
            DialogVariant.Danger);

        if (confirmed)
        {
            await ViewModel.DeleteEnvelopeAsync(env.EnvelopeId);
        }
    }

    private async Task ShowAllocateDialogAsync(Category? preselected)
    {
        var isEn = string.Equals(_loc.CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);

        // Load ALL expense categories so users can allocate new ones OR update existing envelope limits.
        var allCatsRes = await _categoryService.ListCategoriesAsync(ActiveVaultId, CategoryKind.Expense);
        var cats = allCatsRes.IsSuccess && allCatsRes.Value is not null
            ? allCatsRes.Value.ToList()
            : ViewModel.UnallocatedCategories.ToList();

        if (preselected is not null && !cats.Any(c => c.Id == preselected.Id))
        {
            cats.Insert(0, preselected);
        }

        if (cats.Count == 0)
        {
            var goCats = await _dialogService.ConfirmAsync(
                XamlRoot,
                isEn ? "No expense categories yet" : "Chưa có danh mục chi tiêu",
                isEn ? "Create at least one Expense category first before setting a budget envelope." : "Vui lòng tạo ít nhất 1 danh mục Chi tiêu trước khi đặt hạn mức ngân sách.",
                DialogVariant.Standard,
                isEn ? "Open Categories" : "Mở Danh mục");
            if (goCats)
            {
                MainWindow.CurrentInstance?.NavigateToTag("categories");
            }
            return;
        }

        var initialIdx = preselected is not null
            ? Math.Max(0, cats.FindIndex(c => string.Equals(c.Id, preselected.Id, StringComparison.Ordinal)))
            : 0;

        var catCombo = new ComboBox
        {
            Header = _loc.GetString("Budgets.Category", isEn ? "Category" : "Danh mục chi tiêu"),
            ItemsSource = cats,
            DisplayMemberPath = "Name",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        catCombo.SelectedIndex = initialIdx;

        var selectedInitialCat = cats[initialIdx];
        var existingEnv = ViewModel.Envelopes.FirstOrDefault(e => string.Equals(e.CategoryId, selectedInitialCat.Id, StringComparison.Ordinal));

        var amountInput = new CurrencyInput
        {
            Header = _loc.GetString("Budgets.AmountMinor", isEn ? "Monthly Budget Limit" : "Hạn mức ngân sách / tháng"),
            CurrencyCode = ViewModel.BaseCurrency
        };
        amountInput.SetMinorValue(existingEnv is not null ? existingEnv.AllocatedMinor : 2_000_000);

        var rolloverToggle = new ToggleSwitch
        {
            Header = _loc.GetString("Budgets.RolloverEnabled", isEn ? "Enable Rollover to Next Month" : "Chuyển phần dư sang tháng sau"),
            IsOn = existingEnv?.RolloverEnabled ?? true
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
        panel.Children.Add(catCombo);
        panel.Children.Add(amountInput);
        panel.Children.Add(rolloverToggle);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Budgets.Allocate", isEn ? "Set Budget Envelope" : "Đặt hạn mức ngân sách"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", isEn ? "Save" : "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", isEn ? "Cancel" : "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = true,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        Category? ResolveSelectedCategory() =>
            catCombo.SelectedItem as Category
            ?? (catCombo.SelectedIndex >= 0 && catCombo.SelectedIndex < cats.Count ? cats[catCombo.SelectedIndex] : null);

        void Validate()
        {
            dlg.IsPrimaryButtonEnabled =
                ResolveSelectedCategory() is not null
                && amountInput.TryParseMinor(out var val) && val > 0;
        }

        catCombo.SelectionChanged += (_, _) =>
        {
            if (ResolveSelectedCategory() is { } chosen)
            {
                var env = ViewModel.Envelopes.FirstOrDefault(e => string.Equals(e.CategoryId, chosen.Id, StringComparison.Ordinal));
                if (env is not null)
                {
                    amountInput.SetMinorValue(env.AllocatedMinor);
                    rolloverToggle.IsOn = env.RolloverEnabled;
                }
            }
            Validate();
        };
        amountInput.AmountMinorChanged += (_, _) => Validate();
        dlg.Opened += (_, _) => Validate();

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && ResolveSelectedCategory() is { } selected
            && amountInput.TryParseMinor(out var amt) && amt > 0)
        {
            await ViewModel.SaveEnvelopeAsync(selected.Id, amt, rolloverToggle.IsOn);
        }
    }
}
