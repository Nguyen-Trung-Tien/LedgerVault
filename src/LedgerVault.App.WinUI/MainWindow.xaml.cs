using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.Views;
using LedgerVault.Application.Config;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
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
    private readonly ISettingsService _settingsService;
    private readonly LocalizationService _loc;
    private readonly ThemeService _themeService;
    private readonly PrivacyMaskService _privacyMask;
    private readonly IVaultService _vaultService;
    private readonly IAppLockService _appLockService;

    private static readonly (string Tag, string I18nKey, string FallbackTitle, string Glyph)[] CommandItems =
    [
        ("dashboard", "Nav.Dashboard", "Dashboard", "\uE80F"),
        ("transactions", "Nav.Transactions", "Transactions & Ledger", "\uE8AB"),
        ("accounts", "Nav.Accounts", "Accounts & Wallets", "\uE8C7"),
        ("budgets", "Nav.Budgets", "Envelope Budgets", "\uE9D2"),
        ("forecast", "Nav.Forecast", "Forecast & What-If", "\uE9D9"),
        ("debts", "Nav.Debts", "Cards & Debts", "\uE8C7"),
        ("recurring", "Nav.Recurring", "Recurring & Subscriptions", "\uE823"),
        ("assets", "Nav.Assets", "Assets & Net Worth", "\uE825"),
        ("import", "Nav.Import", "Statement Import", "\uE8B5"),
        ("receipts", "Nav.Receipts", "Receipt Vault", "\uE7C3"),
        ("lock", "Nav.Lock", "Vault Lock", "\uE72E"),
        ("logs", "Nav.Logs", "Logs & Diagnostics", "\uE9F9"),
        ("about", "Nav.About", "About & Updates", "\uE946"),
        ("settings", "Nav.Settings", "Settings", "\uE713")
    ];

    public MainWindow()
    {
        InitializeComponent();

        _settingsService = App.Services.GetRequiredService<ISettingsService>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _themeService = App.Services.GetRequiredService<ThemeService>();
        _privacyMask = App.Services.GetRequiredService<PrivacyMaskService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        _appLockService = App.Services.GetRequiredService<IAppLockService>();

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "LedgerVault.ico");
        if (File.Exists(iconPath))
        {
            _appWindow.SetIcon(iconPath);
        }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        ApplyBackdropWithFallback(isWindowActive: true);
        RestoreSafeWindowBounds();
        ApplyLocalizedLabels();

        _loc.LanguageChanged += OnLanguageChanged;
        Activated += OnWindowActivated;
        Closed += OnWindowClosed;
        _appWindow.Changed += OnAppWindowChanged;

        NavView.SelectedItem = NavView.MenuItems[0];
        NavigateTo("dashboard");
        _ = EnforceStartupLockIfPinConfiguredAsync();
    }

    private async Task EnforceStartupLockIfPinConfiguredAsync()
    {
        try
        {
            var activeVaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            var state = await _appLockService.GetStateAsync(activeVaultId);
            if (state.HasPinConfigured)
            {
                await _appLockService.LockAsync(activeVaultId);
                DispatcherQueue.TryEnqueue(() => NavigateTo("lock"));
            }
        }
        catch
        {
            // Keep app responsive even if initial lock state check fails.
        }
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalizedLabels);
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        var isActive = args.WindowActivationState != WindowActivationState.Deactivated;
        ApplyBackdropWithFallback(isActive);

        var titleBarBgKey = isActive ? "Brush.Surface.L1" : "Brush.Surface.L1.Inactive";
        if (global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(titleBarBgKey, out var brushObj)
            && brushObj is Brush brush)
        {
            AppTitleBar.Background = brush;
        }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidSizeChange)
        {
            var size = sender.Size;
            var clampedW = Math.Max(size.Width, MinWindowWidth);
            var clampedH = Math.Max(size.Height, MinWindowHeight);
            if (clampedW != size.Width || clampedH != size.Height)
            {
                sender.Resize(new SizeInt32(clampedW, clampedH));
            }
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        Closed -= OnWindowClosed;
        _loc.LanguageChanged -= OnLanguageChanged;
        Activated -= OnWindowActivated;
        _appWindow.Changed -= OnAppWindowChanged;
        PersistWindowBounds();
    }

    private void ApplyBackdropWithFallback(bool isWindowActive)
    {
        if (isWindowActive && _uiSettings.AdvancedEffectsEnabled && MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
        }
        else
        {
            SystemBackdrop = null;
        }
    }

    private void RestoreSafeWindowBounds()
    {
        var saved = _settingsService.Current.Window;
        var targetWidth = Math.Max(MinWindowWidth, saved.Width);
        var targetHeight = Math.Max(MinWindowHeight, saved.Height);
        var candidate = new RectInt32(saved.X, saved.Y, targetWidth, targetHeight);

        var displayArea = DisplayArea.GetFromRect(candidate, DisplayAreaFallback.Primary);
        var workArea = displayArea.WorkArea;

        var width = Math.Clamp(targetWidth, MinWindowWidth, Math.Max(MinWindowWidth, workArea.Width - 40));
        var height = Math.Clamp(targetHeight, MinWindowHeight, Math.Max(MinWindowHeight, workArea.Height - 40));

        // Verify saved top-left is inside the resolved display workArea; otherwise re-center on Primary.
        var isVisible = saved.X >= workArea.X
            && saved.Y >= workArea.Y
            && saved.X + 120 <= workArea.X + workArea.Width
            && saved.Y + 80 <= workArea.Y + workArea.Height;

        var x = isVisible ? saved.X : workArea.X + (workArea.Width - width) / 2;
        var y = isVisible ? saved.Y : workArea.Y + (workArea.Height - height) / 2;

        _appWindow.MoveAndResize(new RectInt32(x, y, width, height));
        _themeService.ApplyTheme(RootGrid, _settingsService.Current.ThemeMode);
        _loc.SetLanguage(_settingsService.Current.Language);
    }

    private void PersistWindowBounds()
    {
        try
        {
            var pos = _appWindow.Position;
            var size = _appWindow.Size;
            var updated = _settingsService.Current with
            {
                Language = _loc.CurrentLanguage,
                ThemeMode = _themeService.CurrentThemeMode,
                Window = new WindowSettings
                {
                    X = pos.X,
                    Y = pos.Y,
                    Width = Math.Max(MinWindowWidth, size.Width),
                    Height = Math.Max(MinWindowHeight, size.Height),
                    IsMaximized = _appWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Maximized
                }
            };

            // Fire-and-forget async save (never block the UI thread).
            _ = _settingsService.SaveAsync(updated);
        }
        catch
        {
            // Never throw during window teardown.
        }
    }

    private void ApplyLocalizedLabels()
    {
        foreach (var item in NavView.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag is string tag)
            {
                var def = CommandItems.FirstOrDefault(c => c.Tag == tag);
                if (!string.IsNullOrEmpty(def.I18nKey))
                {
                    item.Content = _loc.GetString(def.I18nKey, def.FallbackTitle);
                }
            }
        }

        foreach (var item in NavView.FooterMenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag is string tag)
            {
                var def = CommandItems.FirstOrDefault(c => c.Tag == tag);
                if (!string.IsNullOrEmpty(def.I18nKey))
                {
                    item.Content = _loc.GetString(def.I18nKey, def.FallbackTitle);
                }
            }
        }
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
            case "transactions":
                ContentFrame.Navigate(typeof(TransactionsPage));
                break;
            case "accounts":
                ContentFrame.Navigate(typeof(AccountsPage));
                break;
            case "lock":
                ContentFrame.Navigate(typeof(AppLockPage));
                break;
            case "logs":
                ContentFrame.Navigate(typeof(LogsDiagnosticsPage));
                break;
            case "about":
                ContentFrame.Navigate(typeof(AboutPage));
                break;
            default:
                var info = CommandItems.FirstOrDefault(i => i.Tag == tag);
                var title = string.IsNullOrEmpty(info.I18nKey)
                    ? tag
                    : _loc.GetString(info.I18nKey, info.FallbackTitle);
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

    private async void OnLockShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        var vaultService = App.Services.GetRequiredService<IVaultService>();
        var lockService = App.Services.GetRequiredService<IAppLockService>();
        await lockService.LockAsync(vaultService.ActiveVaultId);
        NavigateTo("lock");
    }

    private void OnPrivacyMaskShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        var isMasked = _privacyMask.Toggle();
        PrivacyMaskButton.IsChecked = isMasked;
    }

    private void OnPrivacyMaskClick(object sender, RoutedEventArgs e)
    {
        _privacyMask.SetMasked(PrivacyMaskButton.IsChecked ?? false);
    }

    private async Task ShowCommandPaletteAsync()
    {
        var localizedItems = CommandItems
            .Select(i => (i.Tag, Title: _loc.GetString(i.I18nKey, i.FallbackTitle)))
            .ToList();

        var searchBox = new TextBox
        {
            PlaceholderText = _loc.GetString("CommandPalette.Placeholder", "Type a page or command..."),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var listView = new ListView
        {
            Height = 280,
            ItemsSource = localizedItems.Select(i => i.Title).ToList()
        };

        searchBox.TextChanged += (_, _) =>
        {
            var query = searchBox.Text.Trim();
            listView.ItemsSource = string.IsNullOrEmpty(query)
                ? localizedItems.Select(i => i.Title).ToList()
                : localizedItems.Where(i => i.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
                    .Select(i => i.Title)
                    .ToList();
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 420 };
        panel.Children.Add(searchBox);
        panel.Children.Add(listView);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("CommandPalette.Title", "Command Palette"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Open", "Open"),
            CloseButtonText = _loc.GetString("Common.Close", "Close"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot
        };
        Controls.Shared.DialogService.ApplyObsidianDialogStyle(dialog);

        listView.DoubleTapped += (_, _) => dialog.Hide();

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary && listView.SelectedItem is string selectedTitle)
        {
            var match = localizedItems.FirstOrDefault(i => i.Title == selectedTitle);
            if (!string.IsNullOrEmpty(match.Tag))
            {
                NavigateTo(match.Tag);
            }
        }
    }
}
