using System.Globalization;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class RecurringPage : Page
{
    public RecurringViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly IVaultService _vaultService;

    public RecurringPage()
    {
        ViewModel = App.Services.GetRequiredService<RecurringViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += async (_, _) => await ViewModel.LoadAsync();
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Recurring", "Recurring & Subscription Radar");
        PageShell.Subtitle = _loc.GetString("Recurring.Subtitle", "Automated bill reminders and 1-click idempotent double-entry posting.");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Refresh");
        AddRuleText.Text = _loc.GetString("Recurring.AddRule", "Add Rule");
        RulesHeading.Text = _loc.GetString("Recurring.RulesHeading", "Scheduled Recurring Rules");
        MonthlyCard.Label = _loc.GetString("Recurring.MonthlyTotal", "ANNUALIZED MONTHLY");
        YearlyCard.Label = _loc.GetString("Recurring.YearlyTotal", "ANNUALIZED YEARLY");
        DueCountCard.Label = _loc.GetString("Recurring.DueSoonCount", "OVERDUE / DUE SOON");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();
    private async void OnPostNowClick(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string id }) await ViewModel.PostNowAsync(id); }
    private async void OnSkipClick(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string id }) await ViewModel.SkipAsync(id); }
    private async void OnDeleteClick(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string id }) await ViewModel.DeleteAsync(id); }

    private async void OnAddRuleClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Accounts.Count < 2)
        {
            return;
        }

        var nameBox = new TextBox { Header = "Name", PlaceholderText = "Internet / Rent / Netflix" };
        var amountBox = new NumberBox { Header = "Amount", Minimum = 1, Value = 500000 };
        var freqCombo = new ComboBox { Header = "Frequency", HorizontalAlignment = HorizontalAlignment.Stretch };
        freqCombo.Items.Add(RecurringFrequency.Monthly);
        freqCombo.Items.Add(RecurringFrequency.Weekly);
        freqCombo.Items.Add(RecurringFrequency.Quarterly);
        freqCombo.Items.Add(RecurringFrequency.Yearly);
        freqCombo.SelectedIndex = 0;

        var fromCombo = new ComboBox { Header = "From Account", ItemsSource = ViewModel.Accounts, DisplayMemberPath = "Account.Name", SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var toCombo = new ComboBox { Header = "To Account", ItemsSource = ViewModel.Accounts, DisplayMemberPath = "Account.Name", SelectedIndex = 1, HorizontalAlignment = HorizontalAlignment.Stretch };

        var panel = new StackPanel { Spacing = 10, MinWidth = 360 };
        panel.Children.Add(nameBox);
        panel.Children.Add(amountBox);
        panel.Children.Add(freqCombo);
        panel.Children.Add(fromCombo);
        panel.Children.Add(toCombo);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Recurring.AddRule", "Add Recurring Rule"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Save"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && fromCombo.SelectedItem is AccountSummary fromAcc
            && toCombo.SelectedItem is AccountSummary toAcc)
        {
            var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            await ViewModel.SaveRuleAsync(new SaveRecurringRuleRequest(
                vaultId, null, nameBox.Text, (RecurringFrequency)freqCombo.SelectedItem, 1, today.Day,
                today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 3,
                (long)Math.Round(amountBox.Value), fromAcc.Account.Currency, fromAcc.Account.Id, toAcc.Account.Id, null, true));
        }
    }
}
