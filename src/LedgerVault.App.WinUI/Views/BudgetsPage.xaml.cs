using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class BudgetsPage : Page
{
    public BudgetsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;

    public BudgetsPage()
    {
        ViewModel = App.Services.GetRequiredService<BudgetsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += async (_, _) => await ViewModel.LoadAsync();
    }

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
        var cats = ViewModel.UnallocatedCategories.ToList();
        if (preselected is not null && !cats.Any(c => c.Id == preselected.Id))
        {
            cats.Insert(0, preselected);
        }

        var catCombo = new ComboBox
        {
            Header = _loc.GetString("Budgets.Category", "Category"),
            ItemsSource = cats,
            DisplayMemberPath = "Name",
            SelectedItem = preselected ?? cats.FirstOrDefault(),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var amountBox = new NumberBox
        {
            Header = _loc.GetString("Budgets.AmountMinor", "Monthly Budget Amount"),
            Minimum = 0,
            Value = 2000000
        };
        var rolloverToggle = new ToggleSwitch
        {
            Header = _loc.GetString("Budgets.RolloverEnabled", "Enable Rollover to Next Month"),
            IsOn = true
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
        panel.Children.Add(catCombo);
        panel.Children.Add(amountBox);
        panel.Children.Add(rolloverToggle);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Budgets.Allocate", "Set Budget Envelope"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Save"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && catCombo.SelectedItem is Category selected)
        {
            var amt = double.IsNaN(amountBox.Value) ? 0L : (long)Math.Round(amountBox.Value);
            await ViewModel.SaveEnvelopeAsync(selected.Id, amt, rolloverToggle.IsOn);
        }
    }
}
