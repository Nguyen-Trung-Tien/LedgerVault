using LedgerVault.App.WinUI.Views;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI.ViewManagement;

namespace LedgerVault.App.WinUI;

public sealed partial class MainWindow : Window
{
    private const int MinWindowWidth = 1024;
    private const int MinWindowHeight = 680;
    private readonly AppWindow _appWindow;
    private readonly UISettings _uiSettings = new();

    private static readonly (string Tag, string Title, string Glyph)[] CommandItems =
    [
        ("dashboard", "Dashboard", "\uE80F"),
        ("transactions", "Transactions & Ledger", "\uE8AB"),
        ("accounts", "Accounts & Wallets", "\uE8C7"),
        ("budgets", "Envelope Budgets", "\uE9D2"),
        ("forecast", "Forecast & What-If", "\uE9D9"),
        ("debts", "Cards & Debts", "\uE8C7"),
        ("recurring", "Recurring & Subscriptions", "\uE823"),
        ("assets", "Assets & Net Worth", "\uE825"),
        ("import", "Statement Import", "\uE8B5"),
        ("receipts", "Receipt Vault", "\uE7C3"),
        ("logs", "Logs & Diagnostics", "\uE9F9"),
        ("about", "About & Updates", "\uE946"),
        ("settings", "Settings", "\uE713")
    ];

    public MainWindow()
    {
        InitializeComponent();

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        ApplyBackdropWithFallback();
        ApplySafeInitialBounds();

        NavView.SelectedItem = NavView.MenuItems[0];
        NavigateTo("dashboard");
    }

    private void ApplyBackdropWithFallback()
    {
        if (_uiSettings.AdvancedEffectsEnabled && MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }
        else
        {
            SystemBackdrop = null;
        }
    }

    private void ApplySafeInitialBounds()
    {
        const int targetWidth = 1360;
        const int targetHeight = 840;

        var displayArea = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
        var workArea = displayArea.WorkArea;
        var width = Math.Clamp(targetWidth, MinWindowWidth, Math.Max(MinWindowWidth, workArea.Width - 40));
        var height = Math.Clamp(targetHeight, MinWindowHeight, Math.Max(MinWindowHeight, workArea.Height - 40));
        var x = workArea.X + (workArea.Width - width) / 2;
        var y = workArea.Y + (workArea.Height - height) / 2;

        _appWindow.MoveAndResize(new RectInt32(x, y, width, height));
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            NavigateTo("settings");
            return;
        }

        if (args.SelectedItemContainer?.Tag is string tag)
        {
            NavigateTo(tag);
        }
    }

    private void NavigateTo(string tag)
    {
        switch (tag)
        {
            case "dashboard":
                ContentFrame.Navigate(typeof(DashboardPage));
                break;
            case "logs":
                ContentFrame.Navigate(typeof(LogsDiagnosticsPage));
                break;
            default:
                var info = CommandItems.FirstOrDefault(i => i.Tag == tag);
                var title = string.IsNullOrEmpty(info.Title) ? tag : info.Title;
                var glyph = string.IsNullOrEmpty(info.Glyph) ? "\uE8F1" : info.Glyph;
                ContentFrame.Navigate(typeof(PlaceholderPage), new PlaceholderNavArgs(title, glyph));
                break;
        }
    }

    private async void OnCommandPaletteClick(object sender, RoutedEventArgs e)
    {
        await ShowCommandPaletteAsync();
    }

    private async void OnCommandPaletteShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowCommandPaletteAsync();
    }

    private void OnPrivacyMaskShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        PrivacyMaskButton.IsChecked = !(PrivacyMaskButton.IsChecked ?? false);
    }

    private void OnPrivacyMaskClick(object sender, RoutedEventArgs e)
    {
        // Phase 1 shell toggle state; bound to numeric views in Phase 4.
    }

    private async Task ShowCommandPaletteAsync()
    {
        var searchBox = new TextBox
        {
            PlaceholderText = "Type a page or command...",
            Margin = new Thickness(0, 0, 0, 8)
        };

        var listView = new ListView
        {
            Height = 280,
            ItemsSource = CommandItems.Select(i => i.Title).ToList()
        };

        searchBox.TextChanged += (_, _) =>
        {
            var query = searchBox.Text.Trim();
            listView.ItemsSource = string.IsNullOrEmpty(query)
                ? CommandItems.Select(i => i.Title).ToList()
                : CommandItems.Where(i => i.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
                    .Select(i => i.Title)
                    .ToList();
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 420 };
        panel.Children.Add(searchBox);
        panel.Children.Add(listView);

        var dialog = new ContentDialog
        {
            Title = "Command Palette",
            Content = panel,
            PrimaryButtonText = "Open",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot
        };

        listView.DoubleTapped += (_, _) => dialog.Hide();

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary && listView.SelectedItem is string selectedTitle)
        {
            var match = CommandItems.FirstOrDefault(i => i.Title == selectedTitle);
            if (!string.IsNullOrEmpty(match.Tag))
            {
                NavigateTo(match.Tag);
            }
        }
    }
}
