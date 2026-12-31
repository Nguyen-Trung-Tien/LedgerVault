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

public interface IPageShortcutTarget
{
    void OnFocusSearchShortcut() { }
    void OnRefreshShortcut() { }
    void OnEscapeShortcut() { }
    void OnQuickNewShortcut() { }
    void OnSaveShortcut() { }
}

public sealed partial class MainWindow : Window
{
    private const int MinLogicalWidth = 640;
    private const int MinLogicalHeight = 560;
    private readonly AppWindow _appWindow;
    private readonly UISettings _uiSettings = new();
    private readonly ISettingsService _settingsService;
    private readonly LocalizationService _loc;
    private readonly ThemeService _themeService;
    private readonly PrivacyMaskService _privacyMask;
    private readonly IVaultService _vaultService;
    private readonly IAppLockService _appLockService;
    private readonly WindowBreakpointService _breakpointService;
    private readonly ToastNotificationService _toastService;
    private readonly DirtyStateService _dirtyStateService;
    private readonly InactivityLockService _inactivityLockService;
    private readonly IReceiptVaultService _receiptVaultService;
    private string _currentTag = "dashboard";
    private bool _suppressNavSelection;
    private bool _isWindowActive = true;
    private bool _userPreferredPaneOpen = true;
    private bool _isApplyingResponsiveChrome;
    private bool _allowCloseAfterDirtyCheck;
    private WindowBreakpoint? _lastAppliedBreakpoint;

    private static readonly (string Tag, string I18nKey, string FallbackTitle, string Glyph)[] CommandItems =
    [
        ("dashboard", "Nav.Dashboard", "Dashboard", "\uE80F"),
        ("transactions", "Nav.Transactions", "Transactions & Ledger", "\uE8AB"),
        ("accounts", "Nav.Accounts", "Accounts & Wallets", "\uE8C7"),
        ("budgets", "Nav.Budgets", "Envelope Budgets", "\uE9D2"),
        ("forecast", "Nav.Forecast", "Forecast & What-If", "\uE9D9"),
        ("categories", "Nav.Categories", "Danh mục", "\uE8EC"),
        ("debts", "Nav.Debts", "Thẻ & Nợ", "\uE8C7"),
        ("recurring", "Nav.Recurring", "Recurring & Subscriptions", "\uE823"),
        ("assets", "Nav.Assets", "Assets & Net Worth", "\uE825"),
        ("import", "Nav.Import", "Statement Import", "\uE8B5"),
        ("receipts", "Nav.Receipts", "Receipt Vault", "\uE7C3"),
        ("lock", "Nav.Lock", "Vault Lock", "\uE72E"),
        ("logs", "Nav.Logs", "Logs & Diagnostics", "\uE9F9"),
        ("about", "Nav.About", "About & Updates", "\uE946"),
        ("settings", "Nav.Settings", "Settings", "\uE713")
    ];

    public static MainWindow? CurrentInstance { get; private set; }

    public MainWindow()
    {
        CurrentInstance = this;
        InitializeComponent();

        _settingsService = App.Services.GetRequiredService<ISettingsService>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _themeService = App.Services.GetRequiredService<ThemeService>();
        _privacyMask = App.Services.GetRequiredService<PrivacyMaskService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        _appLockService = App.Services.GetRequiredService<IAppLockService>();
        _breakpointService = App.Services.GetRequiredService<WindowBreakpointService>();
        _toastService = App.Services.GetRequiredService<ToastNotificationService>();
        ToastHost.AttachService(_toastService);
        _dirtyStateService = App.Services.GetRequiredService<DirtyStateService>();
        _inactivityLockService = App.Services.GetRequiredService<InactivityLockService>();
        _receiptVaultService = App.Services.GetRequiredService<IReceiptVaultService>();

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

        _privacyMask.SetMasked(_settingsService.Current.PrivacyMaskEnabled);
        UpdatePrivacyMaskButtonState(_privacyMask.IsMasked);

        _loc.LanguageChanged += OnLanguageChanged;
        _themeService.ThemeApplied += OnThemeApplied;
        RootGrid.ActualThemeChanged += OnRootActualThemeChanged;
        _vaultService.ActiveVaultChanged += OnActiveVaultChanged;
        _appLockService.LockStateChanged += OnLockStateChanged;
        _privacyMask.MaskChanged += OnPrivacyMaskChanged;
        _inactivityLockService.LockRequested += OnInactivityLockRequested;
        Activated += OnWindowActivated;
        Closed += OnWindowClosed;
        _appWindow.Changed += OnAppWindowChanged;
        _appWindow.Closing += OnAppWindowClosing;

        // Wire Ctrl+, (Open Settings) via KeyDown since VirtualKey.OemComma isn't in XAML VirtualKey enum.
        RootGrid.PreviewKeyDown += OnRootPreviewKeyDown;

        SyncTitleBarTheme(isActive: true);
        SyncNavHeaderVisibility(NavView.IsPaneOpen);

        // WinUI 3 materializes NavView.SettingsItem only after Loaded; re-apply labels then so "Settings" is localized.
        NavView.Loaded += OnNavViewLoaded;
        ContentFrame.Navigated += (_, navArgs) => TrackActivePageViewModel(navArgs.Content);
        Views.ReceiptVaultPage.ScrubTempPdfPreviews();

        _inactivityLockService.Start(DispatcherQueue);
        _ = InitializeStartupFlowAsync();
        _ = CheckForUpdatesBackgroundAsync();
    }

    public void ForceExitForUpdate()
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            await PersistWindowBoundsAsync();
            _allowCloseAfterDirtyCheck = true;
            Close();
            Microsoft.UI.Xaml.Application.Current.Exit();
        });
    }

    private async Task CheckForUpdatesBackgroundAsync()
    {
        try
        {
            await Task.Delay(2500);
            var updater = App.Services.GetService<IAppUpdateService>();
            if (updater is null)
            {
                return;
            }

            var ver = typeof(MainWindow).Assembly.GetName().Version;
            var currentVersion = ver is null ? "1.2.0" : $"{ver.Major}.{ver.Minor}.{ver.Build}";
            var res = await updater.CheckForUpdatesAsync(currentVersion);
            if (res.IsSuccess && res.Value is { IsUpdateAvailable: true } info)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    UpdateAvailableButtonText.Text = _loc.Format("TitleBar.UpdateAvailable", "Cập nhật v{0}", info.LatestVersion);
                    ToolTipService.SetToolTip(UpdateAvailableButton, _loc.Format("TitleBar.UpdateAvailableTooltip", "Có phiên bản mới v{0} — bấm để cài đặt tự động", info.LatestVersion));
                    UpdateAvailableButton.Visibility = Visibility.Visible;
                });
            }
        }
        catch
        {
            // Local-first app: silently ignore offline/network errors on background check.
        }
    }

    private async void OnUpdateAvailableClick(object sender, RoutedEventArgs e)
    {
        if (await _dirtyStateService.CanLeaveCurrentPageAsync(RootGrid.XamlRoot))
        {
            _currentTag = "about";
            SyncNavSelection("about");
            ContentFrame.Navigate(typeof(SettingsPage), "about");
        }
    }

    private void OnNavViewLoaded(object sender, RoutedEventArgs e)
    {
        NavView.Loaded -= OnNavViewLoaded;
        ApplyLocalizedLabels();
    }

    public void NavigateToTag(string tag)
    {
        DispatcherQueue.TryEnqueue(async () => await TryNavigateToAsync(tag));
    }

    public void ShowCriticalFallback(ErrorFallbackArgs args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ContentFrame.Navigate(typeof(ErrorFallbackPage), args);
        });
    }

    private async Task InitializeStartupFlowAsync()
    {
        try
        {
            // 1. Resolve registry & restore LastVaultId BEFORE loading any page or checking PIN.
            var vaultsRes = await _vaultService.ListVaultsAsync();
            var activeVaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            var activeName = vaultsRes.IsSuccess && vaultsRes.Value is not null
                ? vaultsRes.Value.FirstOrDefault(v => string.Equals(v.Id, activeVaultId, StringComparison.OrdinalIgnoreCase))?.Name ?? activeVaultId
                : activeVaultId;

            var askOnStartup = _settingsService.Current.AskVaultOnStartup;
            var lockState = await _appLockService.GetStateAsync(activeVaultId);
            var shouldShowLockOrPicker = lockState.HasPinConfigured || askOnStartup;

            if (lockState.HasPinConfigured)
            {
                await _appLockService.LockAsync(activeVaultId);
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                ActiveVaultBadgeText.Text = activeName;
                if (shouldShowLockOrPicker)
                {
                    UpdateLockChrome(isLocked: lockState.HasPinConfigured);
                    NavigateTo("lock", suppressTransition: true);
                }
                else
                {
                    UpdateLockChrome(isLocked: false);
                    NavigateTo("dashboard", suppressTransition: true);
                }
            });
        }
        catch
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                UpdateLockChrome(isLocked: false);
                NavigateTo("dashboard", suppressTransition: true);
            });
        }
    }

    private async void OnInactivityLockRequested(object? sender, EventArgs e)
    {
        try
        {
            var activeVaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            var state = await _appLockService.GetStateAsync(activeVaultId);
            if (state.HasPinConfigured && !state.IsLocked)
            {
                await _appLockService.LockAsync(activeVaultId);
                DispatcherQueue.TryEnqueue(() => NavigateTo("lock"));
            }
        }
        catch
        {
            // Non-fatal background lock check.
        }
    }

    private readonly HashSet<IDisposable> _trackedPageViewModels = [];

    private void OnLockStateChanged(object? sender, AppLockState state)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (state.IsLocked)
            {
                Views.ReceiptVaultPage.ScrubTempPdfPreviews();
                ClearPageCache();
            }
            UpdateLockChrome(state.IsLocked);
        });
    }

    private void TrackActivePageViewModel(object? pageContent)
    {
        if (pageContent is null)
        {
            return;
        }

        var vmProp = pageContent.GetType().GetProperty("ViewModel");
        if (vmProp?.GetValue(pageContent) is IDisposable disposable)
        {
            _trackedPageViewModels.Add(disposable);
        }
    }

    private void ClearPageCache()
    {
        var currentVm = ContentFrame.Content?.GetType().GetProperty("ViewModel")?.GetValue(ContentFrame.Content) as IDisposable;
        var cacheSize = ContentFrame.CacheSize;
        ContentFrame.CacheSize = 0;
        ContentFrame.CacheSize = cacheSize > 0 ? cacheSize : 14;

        // UI-P0-04: Dispose all evicted cached page ViewModels to eliminate zombie event subscriptions & reload storms
        var toDispose = _trackedPageViewModels.Where(vm => !ReferenceEquals(vm, currentVm)).ToList();
        foreach (var vm in toDispose)
        {
            _trackedPageViewModels.Remove(vm);
            try { vm.Dispose(); } catch { }
        }
    }

    private void UpdateLockChrome(bool isLocked)
    {
        CommandPaletteTrigger.IsEnabled = !isLocked;
        LockVaultTitleBarButton.IsEnabled = !isLocked;
        QuickAddTitleBarButton.IsEnabled = !isLocked;
        VaultBadgeButton.IsEnabled = !isLocked;
        NavView.IsPaneToggleButtonVisible = !isLocked;
        if (isLocked)
        {
            _lastAppliedBreakpoint = null;
            _isApplyingResponsiveChrome = true;
            try
            {
                NavView.IsPaneOpen = false;
                NavView.PaneDisplayMode = NavigationViewPaneDisplayMode.LeftMinimal;
                SyncNavHeaderVisibility(isPaneOpen: false);
            }
            finally
            {
                _isApplyingResponsiveChrome = false;
            }
        }
        else
        {
            _lastAppliedBreakpoint = null;
            var effectiveWidth = RootGrid.ActualWidth > 100
                ? RootGrid.ActualWidth
                : (_appWindow.Size.Width > 100 ? _appWindow.Size.Width : 1280);
            ApplyResponsiveChrome(effectiveWidth);
            NavView.IsPaneToggleButtonVisible = true;
            SyncNavHeaderVisibility(NavView.IsPaneOpen);
        }
    }

    private void OnActiveVaultChanged(object? sender, string vaultId)
    {
        _receiptVaultService.ClearMemoryCache();
        Views.ReceiptVaultPage.ScrubTempPdfPreviews();
        DispatcherQueue.TryEnqueue(ClearPageCache);
        _ = RefreshActiveVaultBadgeAsync();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_appLockService.IsLocked && ContentFrame.Content is not AppLockPage)
            {
                if (ContentFrame.Content is IPageShortcutTarget target)
                {
                    target.OnRefreshShortcut();
                }
                else
                {
                    NavigateTo(_currentTag, suppressTransition: true);
                }
            }
        });
    }

    private async Task RefreshActiveVaultBadgeAsync()
    {
        try
        {
            var vaultsRes = await _vaultService.ListVaultsAsync();
            var activeId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            var activeName = vaultsRes.IsSuccess && vaultsRes.Value is not null
                ? vaultsRes.Value.FirstOrDefault(v => string.Equals(v.Id, activeId, StringComparison.OrdinalIgnoreCase))?.Name ?? activeId
                : activeId;

            DispatcherQueue.TryEnqueue(() =>
            {
                ActiveVaultBadgeText.Text = activeName;
            });
        }
        catch
        {
            // Keep existing label on transient error.
        }
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalizedLabels);
    }

    private void OnUserActivityPointer(object sender, PointerRoutedEventArgs e) => _inactivityLockService.RecordActivity();
    private void OnUserActivityKey(object sender, KeyRoutedEventArgs e) => _inactivityLockService.RecordActivity();

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var logicalW = e.NewSize.Width;
        _breakpointService.UpdateWidth(logicalW);
        ToastHost.UpdateViewportWidth(logicalW);
        ApplyResponsiveChrome(logicalW);
    }

    private void OnNavPaneOpening(NavigationView sender, object args)
    {
        SyncNavHeaderVisibility(isPaneOpen: true);
        if (!_isApplyingResponsiveChrome && !_appLockService.IsLocked && NavView.PaneDisplayMode == NavigationViewPaneDisplayMode.Left)
        {
            _userPreferredPaneOpen = true;
        }
    }

    private void OnNavPaneClosing(NavigationView sender, NavigationViewPaneClosingEventArgs args)
    {
        SyncNavHeaderVisibility(isPaneOpen: false);
        if (!_isApplyingResponsiveChrome && !_appLockService.IsLocked && NavView.PaneDisplayMode == NavigationViewPaneDisplayMode.Left)
        {
            _userPreferredPaneOpen = false;
        }
    }

    private void SyncNavHeaderVisibility(bool isPaneOpen)
    {
        var headerVis = isPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        var sepVis = isPaneOpen ? Visibility.Collapsed : Visibility.Visible;

        NavHeaderDaily.Visibility = headerVis;
        NavHeaderPlanning.Visibility = headerVis;
        NavHeaderWealth.Visibility = headerVis;
        NavHeaderTools.Visibility = headerVis;

        NavSepPlanning.Visibility = sepVis;
        NavSepWealth.Visibility = sepVis;
        NavSepTools.Visibility = sepVis;
    }

    private void ApplyResponsiveChrome(double logicalW)
    {
        _isApplyingResponsiveChrome = true;
        try
        {
            if (_appLockService.IsLocked)
            {
                NavView.IsPaneOpen = false;
                NavView.PaneDisplayMode = NavigationViewPaneDisplayMode.LeftMinimal;
                SyncNavHeaderVisibility(isPaneOpen: false);
                return;
            }

            var effectiveWidth = logicalW > 100
                ? logicalW
                : (_appWindow.Size.Width > 100 ? _appWindow.Size.Width : 1280);
            var wasNarrowMode = NavView.PaneDisplayMode != NavigationViewPaneDisplayMode.Left;
            var bp = WindowBreakpointService.Resolve(effectiveWidth);
            if (_lastAppliedBreakpoint == bp && NavView.PaneDisplayMode != NavigationViewPaneDisplayMode.LeftMinimal)
            {
                SyncNavHeaderVisibility(NavView.IsPaneOpen);
                return;
            }
            _lastAppliedBreakpoint = bp;

            switch (bp)
            {
                case WindowBreakpoint.UltraCompact:
                    NavView.PaneDisplayMode = NavigationViewPaneDisplayMode.LeftMinimal;
                    NavView.IsPaneOpen = false;
                    BrandTitleText.Visibility = Visibility.Collapsed;
                    ActiveVaultBadgeText.Visibility = Visibility.Collapsed;
                    CommandPaletteTrigger.MinWidth = 36;
                    CommandPaletteTriggerText.Visibility = Visibility.Collapsed;
                    QuickAddTitleBarText.Visibility = Visibility.Collapsed;
                    break;

                case WindowBreakpoint.Compact:
                    NavView.PaneDisplayMode = NavigationViewPaneDisplayMode.LeftCompact;
                    NavView.IsPaneOpen = false;
                    BrandTitleText.Visibility = Visibility.Visible;
                    ActiveVaultBadgeText.Visibility = Visibility.Visible;
                    CommandPaletteTrigger.MinWidth = 150;
                    CommandPaletteTriggerText.Visibility = Visibility.Visible;
                    QuickAddTitleBarText.Visibility = Visibility.Collapsed;
                    break;

                case WindowBreakpoint.Medium:
                    NavView.PaneDisplayMode = NavigationViewPaneDisplayMode.Left;
                    NavView.OpenPaneLength = 220;
                    if (wasNarrowMode)
                    {
                        NavView.IsPaneOpen = _userPreferredPaneOpen;
                    }
                    BrandTitleText.Visibility = Visibility.Visible;
                    ActiveVaultBadgeText.Visibility = Visibility.Visible;
                    CommandPaletteTrigger.MinWidth = 220;
                    CommandPaletteTriggerText.Visibility = Visibility.Visible;
                    QuickAddTitleBarText.Visibility = Visibility.Visible;
                    break;

                default:
                    NavView.PaneDisplayMode = NavigationViewPaneDisplayMode.Left;
                    NavView.OpenPaneLength = 240;
                    if (wasNarrowMode)
                    {
                        NavView.IsPaneOpen = _userPreferredPaneOpen;
                    }
                    BrandTitleText.Visibility = Visibility.Visible;
                    ActiveVaultBadgeText.Visibility = Visibility.Visible;
                    CommandPaletteTrigger.MinWidth = 260;
                    CommandPaletteTriggerText.Visibility = Visibility.Visible;
                    QuickAddTitleBarText.Visibility = Visibility.Visible;
                    break;
            }

            SyncNavHeaderVisibility(NavView.IsPaneOpen);
        }
        finally
        {
            _isApplyingResponsiveChrome = false;
        }
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        _isWindowActive = args.WindowActivationState != WindowActivationState.Deactivated;
        ApplyBackdropWithFallback(_isWindowActive);
        SyncTitleBarTheme(_isWindowActive);
    }

    private void OnThemeApplied(object? sender, ElementTheme theme)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ClearPageCache();
            SyncTitleBarTheme(_isWindowActive);
        });
    }

    private void OnRootActualThemeChanged(FrameworkElement sender, object args)
    {
        ClearPageCache();
        SyncTitleBarTheme(_isWindowActive);
    }

    private void SyncTitleBarTheme(bool isActive)
    {
        var theme = RootGrid.ActualTheme;
        var titleBarBgKey = isActive ? "Brush.Surface.L1" : "Brush.Surface.L1.Inactive";
        if (ThemeService.ResolveBrush(titleBarBgKey, theme) is Brush titleBarBrush)
        {
            AppTitleBar.Background = titleBarBrush;
        }

        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        var titleBar = _appWindow.TitleBar;
        var bgColor = ThemeService.ResolveColor(titleBarBgKey, theme);
        var fgColor = ThemeService.ResolveColor("Brush.Text.Primary", theme);
        var inactiveFgColor = ThemeService.ResolveColor("Brush.Text.Secondary.Inactive", theme);
        var hoverBgColor = ThemeService.ResolveColor("Brush.Row.Hover", theme);
        var pressedBgColor = ThemeService.ResolveColor("Brush.Row.Selected", theme);

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        if (bgColor is { } bg)
        {
            titleBar.BackgroundColor = bg;
            titleBar.InactiveBackgroundColor = bg;
        }

        if (fgColor is { } fg)
        {
            titleBar.ForegroundColor = fg;
            titleBar.ButtonForegroundColor = fg;
            titleBar.ButtonHoverForegroundColor = fg;
            titleBar.ButtonPressedForegroundColor = fg;
        }

        if (inactiveFgColor is { } ifg)
        {
            titleBar.InactiveForegroundColor = ifg;
            titleBar.ButtonInactiveForegroundColor = ifg;
        }

        if (hoverBgColor is { } hbg)
        {
            titleBar.ButtonHoverBackgroundColor = hbg;
        }

        if (pressedBgColor is { } pbg)
        {
            titleBar.ButtonPressedBackgroundColor = pbg;
        }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidSizeChange)
        {
            var scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
            var minPhysicalW = (int)Math.Round(MinLogicalWidth * scale);
            var minPhysicalH = (int)Math.Round(MinLogicalHeight * scale);
            var size = sender.Size;
            var clampedW = Math.Max(size.Width, minPhysicalW);
            var clampedH = Math.Max(size.Height, minPhysicalH);
            if (clampedW != size.Width || clampedH != size.Height)
            {
                sender.Resize(new SizeInt32(clampedW, clampedH));
            }
        }
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowCloseAfterDirtyCheck)
        {
            return;
        }

        if (_dirtyStateService.IsDirty)
        {
            args.Cancel = true;
            var allowed = await _dirtyStateService.CanLeaveCurrentPageAsync(RootGrid.XamlRoot);
            if (!allowed)
            {
                return;
            }

            Views.ReceiptVaultPage.ScrubTempPdfPreviews();
            await PersistWindowBoundsAsync();
            _allowCloseAfterDirtyCheck = true;
            Close();
            return;
        }

        // Prevent close race while PersistWindowBoundsAsync is awaiting SettingsStore
        args.Cancel = true;
        Views.ReceiptVaultPage.ScrubTempPdfPreviews();
        await PersistWindowBoundsAsync();
        _allowCloseAfterDirtyCheck = true;
        Close();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        Closed -= OnWindowClosed;
        _loc.LanguageChanged -= OnLanguageChanged;
        _themeService.ThemeApplied -= OnThemeApplied;
        RootGrid.ActualThemeChanged -= OnRootActualThemeChanged;
        RootGrid.PreviewKeyDown -= OnRootPreviewKeyDown;
        _vaultService.ActiveVaultChanged -= OnActiveVaultChanged;
        _appLockService.LockStateChanged -= OnLockStateChanged;
        _privacyMask.MaskChanged -= OnPrivacyMaskChanged;
        _inactivityLockService.LockRequested -= OnInactivityLockRequested;
        _inactivityLockService.Stop();
        Activated -= OnWindowActivated;
        _appWindow.Changed -= OnAppWindowChanged;
        _appWindow.Closing -= OnAppWindowClosing;
        _receiptVaultService.ClearMemoryCache();
    }

    private async void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_appLockService.IsLocked)
        {
            return;
        }

        // Ctrl+, opens Settings (Windows OEM_COMMA virtual key = 0xBC / 188)
        if ((int)e.Key == 188
            && Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            e.Handled = true;
            await TryNavigateToAsync("settings");
        }
    }

    private void OnPrivacyMaskChanged(object? sender, bool isMasked)
    {
        DispatcherQueue.TryEnqueue(() => UpdatePrivacyMaskButtonState(isMasked));
    }

    private void UpdatePrivacyMaskButtonState(bool isMasked)
    {
        PrivacyMaskTitleBarIcon.Glyph = isMasked ? "\uED1A" : "\uE7B3";
        ToolTipService.SetToolTip(
            PrivacyMaskTitleBarButton,
            _loc.GetString(isMasked ? "TitleBar.PrivacyMaskOffTooltip" : "TitleBar.PrivacyMaskOnTooltip",
                isMasked ? "Hiện số tiền (Ctrl+Shift+M)" : "Ẩn số tiền (Ctrl+Shift+M)"));
    }

    private void OnPrivacyMaskButtonClick(object sender, RoutedEventArgs e)
    {
        _ = _privacyMask.Toggle();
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
        var targetWidth = Math.Max(MinLogicalWidth, saved.Width);
        var targetHeight = Math.Max(MinLogicalHeight, saved.Height);
        var candidate = new RectInt32(saved.X, saved.Y, targetWidth, targetHeight);

        var displayArea = DisplayArea.GetFromRect(candidate, DisplayAreaFallback.Primary);
        var workArea = displayArea.WorkArea;

        var width = Math.Clamp(targetWidth, MinLogicalWidth, Math.Max(MinLogicalWidth, workArea.Width - 32));
        var height = Math.Clamp(targetHeight, MinLogicalHeight, Math.Max(MinLogicalHeight, workArea.Height - 32));

        var isVisible = saved.X >= workArea.X
            && saved.Y >= workArea.Y
            && saved.X + 120 <= workArea.X + workArea.Width
            && saved.Y + 80 <= workArea.Y + workArea.Height;

        var x = isVisible ? saved.X : workArea.X + (workArea.Width - width) / 2;
        var y = isVisible ? saved.Y : workArea.Y + (workArea.Height - height) / 2;

        _appWindow.MoveAndResize(new RectInt32(x, y, width, height));
        if (saved.IsMaximized && _appWindow.Presenter is OverlappedPresenter overlapped)
        {
            overlapped.Maximize();
        }
        _themeService.ApplyTheme(RootGrid, _settingsService.Current.ThemeMode);
        _loc.SetLanguage(_settingsService.Current.Language);
    }

    private async Task PersistWindowBoundsAsync()
    {
        try
        {
            var pos = _appWindow.Position;
            var size = _appWindow.Size;
            var updated = _settingsService.Current with
            {
                Language = _loc.CurrentLanguage,
                ThemeMode = _themeService.CurrentThemeMode,
                PrivacyMaskEnabled = _privacyMask.IsMasked,
                LastVaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? _settingsService.Current.LastVaultId : _vaultService.ActiveVaultId,
                Window = new WindowSettings
                {
                    X = pos.X,
                    Y = pos.Y,
                    Width = Math.Max(MinLogicalWidth, size.Width),
                    Height = Math.Max(MinLogicalHeight, size.Height),
                    IsMaximized = _appWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Maximized
                }
            };

            await _settingsService.SaveAsync(updated);
        }
        catch
        {
            // Never throw during window teardown.
        }
    }

    private void ApplyLocalizedLabels()
    {
        var quickSearchLabel = _loc.GetString("TitleBar.QuickSearch", "Tìm nhanh (Ctrl+K)");
        CommandPaletteTriggerText.Text = quickSearchLabel;
        ToolTipService.SetToolTip(CommandPaletteTrigger, quickSearchLabel);
        QuickAddTitleBarText.Text = _loc.GetString("QuickTx.ShortAdd", "Thêm");
        ToolTipService.SetToolTip(QuickAddTitleBarButton, _loc.GetString("QuickTx.Title", "Thêm giao dịch mới (Ctrl+N)"));
        ToolTipService.SetToolTip(VaultBadgeButton, _loc.GetString("TitleBar.SwitchVaultTooltip", "Chuyển đổi hoặc quản lý Két"));
        ToolTipService.SetToolTip(LockVaultTitleBarButton, _loc.GetString("Settings.LockNow", "Khóa két (Ctrl+L)"));
        UpdatePrivacyMaskButtonState(_privacyMask.IsMasked);

        NavHeaderDaily.Content = _loc.GetString("Nav.Group.Daily", "Hằng ngày");
        NavHeaderPlanning.Content = _loc.GetString("Nav.Group.Planning", "Kế hoạch");
        NavHeaderWealth.Content = _loc.GetString("Nav.Group.Wealth", "Tài sản & Nợ");
        NavHeaderTools.Content = _loc.GetString("Nav.Group.Tools", "Công cụ");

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

    private async void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavSelection)
        {
            return;
        }

        var targetTag = args.IsSettingsSelected
            ? "settings"
            : args.SelectedItemContainer?.Tag as string;

        if (string.IsNullOrWhiteSpace(targetTag) || string.Equals(targetTag, _currentTag, StringComparison.Ordinal))
        {
            return;
        }

        if (_appLockService.IsLocked && !string.Equals(targetTag, "lock", StringComparison.Ordinal))
        {
            SyncNavSelection("lock");
            return;
        }

        var allowed = await _dirtyStateService.CanLeaveCurrentPageAsync(RootGrid.XamlRoot);
        if (!allowed)
        {
            SyncNavSelection(_currentTag);
            return;
        }

        if (string.Equals(targetTag, "lock", StringComparison.Ordinal))
        {
            var activeVaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            var state = await _appLockService.GetStateAsync(activeVaultId);
            if (state.HasPinConfigured)
            {
                await _appLockService.LockAsync(activeVaultId);
            }
        }

        NavigateTo(targetTag);
    }

    private async Task TryNavigateToAsync(string tag)
    {
        if (_appLockService.IsLocked && !string.Equals(tag, "lock", StringComparison.Ordinal))
        {
            SyncNavSelection("lock");
            return;
        }

        if (!string.Equals(tag, _currentTag, StringComparison.Ordinal))
        {
            var allowed = await _dirtyStateService.CanLeaveCurrentPageAsync(RootGrid.XamlRoot);
            if (!allowed)
            {
                return;
            }
        }

        NavigateTo(tag);
    }

    private void NavigateTo(string tag, bool suppressTransition = false)
    {
        _currentTag = tag;
        SyncNavSelection(tag);

        if (!string.Equals(tag, "lock", StringComparison.Ordinal) && !_appLockService.IsLocked)
        {
            UpdateLockChrome(isLocked: false);
        }

        var motion = App.Services.GetService<MotionPreferences>();
        Microsoft.UI.Xaml.Media.Animation.NavigationTransitionInfo navTransition =
            (suppressTransition || (motion?.IsReducedMotion ?? false))
                ? new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo()
                : new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo();
        ContentFrame.Opacity = 1.0;

        switch (tag)
        {
            case "dashboard":
                ContentFrame.Navigate(typeof(DashboardPage), null, navTransition);
                break;
            case "transactions":
                ContentFrame.Navigate(typeof(TransactionsPage), null, navTransition);
                break;
            case "accounts":
                ContentFrame.Navigate(typeof(AccountsPage), null, navTransition);
                break;
            case "accounts:create":
                SyncNavSelection("accounts");
                ContentFrame.Navigate(typeof(AccountsPage), "create", navTransition);
                break;
            case "budgets":
                ContentFrame.Navigate(typeof(BudgetsPage), null, navTransition);
                break;
            case "forecast":
                ContentFrame.Navigate(typeof(ForecastPage), null, navTransition);
                break;
            case "categories":
                ContentFrame.Navigate(typeof(CategoriesPage), null, navTransition);
                break;
            case "debts":
                ContentFrame.Navigate(typeof(DebtsPage), null, navTransition);
                break;
            case "recurring":
                ContentFrame.Navigate(typeof(RecurringPage), null, navTransition);
                break;
            case "assets":
                ContentFrame.Navigate(typeof(AssetsPage), null, navTransition);
                break;
            case "import":
                ContentFrame.Navigate(typeof(ImportWizardPage), null, navTransition);
                break;
            case "receipts":
                ContentFrame.Navigate(typeof(ReceiptVaultPage), null, navTransition);
                break;
            case "settings":
                ContentFrame.Navigate(typeof(SettingsPage), "general", navTransition);
                break;
            case "lock":
                ContentFrame.Navigate(typeof(AppLockPage), null, new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo());
                break;
            case "logs":
                ContentFrame.Navigate(typeof(SettingsPage), "logs", navTransition);
                break;
            case "about":
                ContentFrame.Navigate(typeof(SettingsPage), "about", navTransition);
                break;
            default:
                var info = CommandItems.FirstOrDefault(i => i.Tag == tag);
                var title = string.IsNullOrEmpty(info.I18nKey)
                    ? tag
                    : _loc.GetString(info.I18nKey, info.FallbackTitle);
                var glyph = string.IsNullOrEmpty(info.Glyph) ? "\uE8F1" : info.Glyph;
                ContentFrame.Navigate(typeof(PlaceholderPage), new PlaceholderNavArgs(title, glyph), navTransition);
                break;
        }
    }

    private void SyncNavSelection(string tag)
    {
        _suppressNavSelection = true;
        try
        {
            if (string.Equals(tag, "settings", StringComparison.Ordinal)
                || string.Equals(tag, "logs", StringComparison.Ordinal)
                || string.Equals(tag, "about", StringComparison.Ordinal))
            {
                NavView.SelectedItem = NavSettingsItem;
                return;
            }

            var match = NavView.MenuItems.OfType<NavigationViewItem>()
                .Concat(NavView.FooterMenuItems.OfType<NavigationViewItem>())
                .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.Ordinal));

            if (match is not null)
            {
                NavView.SelectedItem = match;
            }
        }
        finally
        {
            _suppressNavSelection = false;
        }
    }

    private async void OnVaultBadgeClick(object sender, RoutedEventArgs e)
    {
        var flyout = new MenuFlyout();
        var vaultsRes = await _vaultService.ListVaultsAsync();
        var activeId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

        if (vaultsRes.IsSuccess && vaultsRes.Value is not null)
        {
            foreach (var v in vaultsRes.Value)
            {
                var isCurrent = string.Equals(v.Id, activeId, StringComparison.OrdinalIgnoreCase);
                var item = new ToggleMenuFlyoutItem
                {
                    Text = $"{v.Name} ({v.BaseCurrency})",
                    IsChecked = isCurrent
                };
                item.Click += async (_, _) =>
                {
                    if (isCurrent)
                    {
                        return;
                    }

                    var allowed = await _dirtyStateService.CanLeaveCurrentPageAsync(RootGrid.XamlRoot);
                    if (!allowed)
                    {
                        return;
                    }

                    var lockState = await _appLockService.GetStateAsync(v.Id);
                    _ = await _vaultService.SwitchVaultAsync(v.Id);
                    if (lockState.HasPinConfigured)
                    {
                        await _appLockService.LockAsync(v.Id);
                        NavigateTo("lock", suppressTransition: true);
                    }
                    else
                    {
                        NavigateTo("dashboard", suppressTransition: true);
                    }
                };
                flyout.Items.Add(item);
            }
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        var createItem = new MenuFlyoutItem
        {
            Text = _loc.GetString("TitleBar.CreateVault", "Tạo két mới..."),
            Icon = new FontIcon { Glyph = "\uE710" }
        };
        createItem.Click += async (_, _) =>
        {
            if (await _dirtyStateService.CanLeaveCurrentPageAsync(RootGrid.XamlRoot))
            {
                _currentTag = "settings";
                SyncNavSelection("settings");
                var reduced = App.Services.GetService<MotionPreferences>()?.IsReducedMotion ?? false;
                Microsoft.UI.Xaml.Media.Animation.NavigationTransitionInfo navTransition = reduced
                    ? new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo()
                    : new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo();
                ContentFrame.Navigate(typeof(SettingsPage), "vaults:create", navTransition);
            }
        };
        flyout.Items.Add(createItem);

        var manageItem = new MenuFlyoutItem
        {
            Text = _loc.GetString("TitleBar.ManageVaults", "Quản lý Két..."),
            Icon = new FontIcon { Glyph = "\uE713" }
        };
        manageItem.Click += async (_, _) =>
        {
            if (await _dirtyStateService.CanLeaveCurrentPageAsync(RootGrid.XamlRoot))
            {
                _currentTag = "settings";
                SyncNavSelection("settings");
                var reduced = App.Services.GetService<MotionPreferences>()?.IsReducedMotion ?? false;
                Microsoft.UI.Xaml.Media.Animation.NavigationTransitionInfo navTransition = reduced
                    ? new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo()
                    : new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo();
                ContentFrame.Navigate(typeof(SettingsPage), "vaults", navTransition);
            }
        };
        flyout.Items.Add(manageItem);

        if (sender is FrameworkElement target)
        {
            flyout.ShowAt(target);
        }
    }

    private async void OnCommandPaletteClick(object sender, RoutedEventArgs e)
    {
        await ShowCommandPaletteAsync();
    }

    private async void OnCommandPaletteShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_appLockService.IsLocked)
        {
            args.Handled = true;
            return;
        }

        args.Handled = true;
        await ShowCommandPaletteAsync();
    }

    public async Task ShowQuickTransactionDialogAsync(
        Controls.Shared.QuickTransactionMode mode = Controls.Shared.QuickTransactionMode.Expense,
        string? preselectedAccountId = null,
        long? prefillAmountMinor = null,
        string? prefillDescription = null)
    {
        if (_appLockService.IsLocked || RootGrid.XamlRoot is null)
        {
            return;
        }

        var dialog = new Controls.Shared.QuickTransactionDialog(
            mode, preselectedAccountId, prefillAmountMinor, prefillDescription)
        {
            XamlRoot = RootGrid.XamlRoot
        };

        var result = await Controls.Shared.DialogService.TryShowExclusiveAsync(dialog);
        if (result is not null && dialog.HasSavedAny && ContentFrame.Content is IPageShortcutTarget target)
        {
            target.OnRefreshShortcut();
        }
    }

    private async void OnQuickAddTitleBarClick(object sender, RoutedEventArgs e)
    {
        await ShowQuickTransactionDialogAsync(Controls.Shared.QuickTransactionMode.Expense);
    }

    private async void OnQuickNewTransactionShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_appLockService.IsLocked)
        {
            args.Handled = true;
            return;
        }

        args.Handled = true;
        await ShowQuickTransactionDialogAsync(Controls.Shared.QuickTransactionMode.Expense);
    }

    private void OnFocusSearchShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ContentFrame.Content is IPageShortcutTarget target)
        {
            args.Handled = true;
            target.OnFocusSearchShortcut();
        }
    }

    private void OnSaveShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ContentFrame.Content is IPageShortcutTarget target)
        {
            args.Handled = true;
            target.OnSaveShortcut();
        }
    }

    private void OnRefreshShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ContentFrame.Content is IPageShortcutTarget target)
        {
            args.Handled = true;
            target.OnRefreshShortcut();
        }
    }

    private void OnEscapeShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ContentFrame.Content is IPageShortcutTarget target)
        {
            args.Handled = true;
            target.OnEscapeShortcut();
        }
    }

    private async void OnLockVaultTitleBarClick(object sender, RoutedEventArgs e) => await LockActiveVaultAsync();

    private async void OnLockShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await LockActiveVaultAsync();
    }

    private async Task LockActiveVaultAsync()
    {
        var activeVaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
        var state = await _appLockService.GetStateAsync(activeVaultId);
        if (state.HasPinConfigured)
        {
            await _appLockService.LockAsync(activeVaultId);
        }
        NavigateTo("lock");
    }

    private void OnPrivacyMaskShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _ = _privacyMask.Toggle();
    }

    private bool _isCommandPaletteOpen;

    private async Task ShowCommandPaletteAsync()
    {
        if (_isCommandPaletteOpen || _appLockService.IsLocked || RootGrid.XamlRoot is null)
        {
            return;
        }

        _isCommandPaletteOpen = true;
        var previousFocus = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot) as Control;
        try
        {
            var localizedItems = CommandItems
            .Select(i => (i.Tag, Title: _loc.GetString(i.I18nKey, i.FallbackTitle)))
            .ToList();

        var searchBox = new TextBox
        {
            PlaceholderText = _loc.GetString("CommandPalette.Placeholder", "Type a page or command..."),
            Margin = new Thickness(0, 0, 0, 8)
        };
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("LedgerTextBoxStyle", out var tbStyle) && tbStyle is Style s)
        {
            searchBox.Style = s;
        }

        var initialTitles = localizedItems.Select(i => i.Title).ToList();
        var listView = new ListView
        {
            Height = 280,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = initialTitles,
            SelectedIndex = initialTitles.Count > 0 ? 0 : -1
        };

        searchBox.TextChanged += (_, _) =>
        {
            var query = searchBox.Text.Trim();
            var filtered = string.IsNullOrEmpty(query)
                ? localizedItems.Select(i => i.Title).ToList()
                : localizedItems.Where(i => i.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
                    .Select(i => i.Title)
                    .ToList();
            listView.ItemsSource = filtered;
            listView.SelectedIndex = filtered.Count > 0 ? 0 : -1;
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

        var confirmedByDoubleTap = false;
        dialog.Opened += (_, _) =>
        {
            if (listView.Items.Count > 0 && listView.SelectedIndex < 0)
            {
                listView.SelectedIndex = 0;
            }
            searchBox.Focus(FocusState.Programmatic);
        };

        searchBox.PreviewKeyDown += (_, keyArgs) =>
        {
            if (keyArgs.Key == Windows.System.VirtualKey.Down)
            {
                if (listView.Items.Count > 0)
                {
                    listView.SelectedIndex = Math.Min(listView.Items.Count - 1, listView.SelectedIndex + 1);
                    listView.ScrollIntoView(listView.SelectedItem);
                }
                keyArgs.Handled = true;
            }
            else if (keyArgs.Key == Windows.System.VirtualKey.Up)
            {
                if (listView.Items.Count > 0)
                {
                    listView.SelectedIndex = Math.Max(0, listView.SelectedIndex - 1);
                    listView.ScrollIntoView(listView.SelectedItem);
                }
                keyArgs.Handled = true;
            }
            else if (keyArgs.Key == Windows.System.VirtualKey.Enter)
            {
                if (listView.SelectedItem is string)
                {
                    confirmedByDoubleTap = true;
                    dialog.Hide();
                }
                keyArgs.Handled = true;
            }
        };

        listView.DoubleTapped += (_, _) =>
        {
            if (listView.SelectedItem is string)
            {
                confirmedByDoubleTap = true;
                dialog.Hide();
            }
        };

        var result = await Controls.Shared.DialogService.TryShowExclusiveAsync(dialog);
        if ((result == ContentDialogResult.Primary || confirmedByDoubleTap) && listView.SelectedItem is string selectedTitle)
        {
            var match = localizedItems.FirstOrDefault(i => i.Title == selectedTitle);
            if (!string.IsNullOrEmpty(match.Tag))
            {
                await TryNavigateToAsync(match.Tag);
            }
        }
        }
        finally
        {
            _isCommandPaletteOpen = false;
            previousFocus?.Focus(FocusState.Programmatic);
        }
    }
}
