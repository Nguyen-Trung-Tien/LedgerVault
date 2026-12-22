using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class AccountsPage : Page
{
    public AccountsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;

    public AccountsPage()
    {
        ViewModel = App.Services.GetRequiredService<AccountsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizedText();
        await ViewModel.LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
    }

    private void ApplyLocalizedText()
    {
        PageTitleText.Text = _loc.GetString("Accounts.Title", "Accounts & Wallets");
        PageSubtitleText.Text = _loc.GetString("Accounts.Subtitle", "Manage cash, bank accounts, savings, cards, and opening balances.");
        AddAccountText.Text = _loc.GetString("Accounts.AddButton", "Add Account");
        RefreshText.Text = _loc.GetString("Accounts.Refresh", "Refresh");
        TotalAssetsLabel.Text = _loc.GetString("Accounts.TotalAssets", "TOTAL ASSETS (VND)");
        TotalLiabilitiesLabel.Text = _loc.GetString("Accounts.TotalLiabilities", "TOTAL LIABILITIES (VND)");
        CountLabel.Text = _loc.GetString("Accounts.CountLabel", "ACCOUNTS LOADED");
        EmptyText.Text = _loc.GetString("Accounts.Empty", "No accounts yet. Click 'Add Account' to create your first wallet or bank account.");
        ShowArchivedToggle.OffContent = _loc.GetString("Accounts.ActiveOnly", "Active only");
        ShowArchivedToggle.OnContent = _loc.GetString("Accounts.ShowArchived", "Show archived");
    }

    private async void OnCreateAccountClick(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Header = _loc.GetString("Accounts.NameHeader", "Account Name"),
            PlaceholderText = _loc.GetString("Accounts.NamePlaceholder", "Cash Wallet, Vietcombank, Visa...")
        };
        var typeCombo = new ComboBox
        {
            Header = _loc.GetString("Accounts.TypeHeader", "Account Type"),
            ItemsSource = new[] { AccountType.Asset, AccountType.Liability },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var subTypeCombo = new ComboBox
        {
            Header = _loc.GetString("Accounts.SubTypeHeader", "Sub-Type"),
            ItemsSource = Enum.GetValues<AccountSubType>(),
            SelectedItem = AccountSubType.Cash,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var currencyCombo = new ComboBox
        {
            Header = _loc.GetString("Accounts.CurrencyHeader", "Currency"),
            ItemsSource = new[] { "VND", "USD" },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var openingBox = new TextBox
        {
            Header = _loc.GetString("Accounts.OpeningBalanceHeader", "Opening Balance (optional, minor units)"),
            PlaceholderText = "0"
        };
        var liquidCheck = new CheckBox
        {
            Content = _loc.GetString("Accounts.IsLiquid", "Liquid (immediately spendable)"),
            IsChecked = true
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(nameBox);
        panel.Children.Add(typeCombo);
        panel.Children.Add(subTypeCombo);
        panel.Children.Add(currencyCombo);
        panel.Children.Add(openingBox);
        panel.Children.Add(liquidCheck);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Accounts.CreateTitle", "Create Account"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Confirm"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var currency = currencyCombo.SelectedItem as string ?? "VND";
        var openingMinor = ParseOpeningBalanceMinor(openingBox.Text, currency);
        var type = typeCombo.SelectedItem is AccountType t ? t : AccountType.Asset;
        var subType = subTypeCombo.SelectedItem is AccountSubType s ? s : AccountSubType.Cash;

        await ViewModel.CreateAccountAsync(
            nameBox.Text,
            type,
            subType,
            currency,
            liquidCheck.IsChecked ?? false,
            openingMinor);
    }

    private async void OnEditAccountClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AccountListItem item })
        {
            return;
        }

        var nameBox = new TextBox
        {
            Header = _loc.GetString("Accounts.NameHeader", "Account Name"),
            Text = item.Name
        };
        var subTypeCombo = new ComboBox
        {
            Header = _loc.GetString("Accounts.SubTypeHeader", "Sub-Type"),
            ItemsSource = Enum.GetValues<AccountSubType>(),
            SelectedItem = item.SubType,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var liquidCheck = new CheckBox
        {
            Content = _loc.GetString("Accounts.IsLiquid", "Liquid (immediately spendable)"),
            IsChecked = item.IsLiquid
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 360 };
        panel.Children.Add(nameBox);
        panel.Children.Add(subTypeCombo);
        panel.Children.Add(liquidCheck);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Accounts.EditTitle", "Edit Account"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Confirm"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var subType = subTypeCombo.SelectedItem is AccountSubType s ? s : item.SubType;
        await ViewModel.UpdateAccountAsync(item, nameBox.Text, subType, liquidCheck.IsChecked ?? false);
    }

    private async void OnToggleArchiveClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AccountListItem item })
        {
            return;
        }

        await ViewModel.ToggleArchiveAsync(item);
    }

    private static long ParseOpeningBalanceMinor(string? input, string currency)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return 0;
        }

        var digits = new string(input.Where(char.IsDigit).ToArray());
        if (string.IsNullOrEmpty(digits))
        {
            return 0;
        }

        return long.TryParse(digits, out var value) ? Math.Max(0, value) : 0;
    }
}
