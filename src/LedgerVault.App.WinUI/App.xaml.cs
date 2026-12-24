using System.Runtime.InteropServices;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using LedgerVault.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Serilog;

namespace LedgerVault.App.WinUI;

public partial class App : Microsoft.UI.Xaml.Application
{
    private const string SingleInstanceMutexName = @"Local\LedgerVault.SingleInstance.v1";
    private const string FocusEventName = @"Local\LedgerVault.FocusExisting.v1";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _focusEvent;
    private RegisteredWaitHandle? _focusWaitHandle;
    private Window? _mainWindow;
    private ILogger<App>? _logger;

    private static App? _instance;
    public static ServiceProvider Services { get; private set; } = null!;

    public App()
    {
        _instance = this;
        InitializeComponent();
        ConfigureServices();
        RegisterGlobalExceptionHandlers();
    }

    public static void ReleaseSingleInstanceLock()
    {
        if (_instance is null)
        {
            return;
        }

        _instance._focusWaitHandle?.Unregister(null);
        _instance._focusWaitHandle = null;
        _instance._focusEvent?.Dispose();
        _instance._focusEvent = null;
        try
        {
            _instance._singleInstanceMutex?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Already released or not owned by current thread.
        }
        _instance._singleInstanceMutex?.Dispose();
        _instance._singleInstanceMutex = null;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (!TryAcquireSingleInstanceLock())
        {
            SignalExistingInstance();
            _logger?.LogInformation("Secondary instance detected; signaled existing window and exiting.");
            Log.CloseAndFlush();
            Environment.Exit(0);
            return;
        }

        _mainWindow = new MainWindow();
        ListenForFocusRequests();
        _mainWindow.Closed += OnMainWindowClosed;
        _mainWindow.Activate();

        // Automatically remove any downloaded Setup .exe left in Temp\updates after silent update completes.
        _ = Task.Run(async () =>
        {
            try
            {
                var updater = Services.GetService<IAppUpdateService>();
                if (updater is not null)
                {
                    await updater.CleanupDownloadedInstallersAsync().ConfigureAwait(false);
                }
            }
            catch
            {
                // Best-effort post-update cleanup; never disrupt startup.
            }
        });

        _logger?.LogInformation("LedgerVault main window activated.");
    }

    private void ConfigureServices()
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddLedgerVaultInfrastructure();
        serviceCollection.AddSingleton<LocalizationService>();
        serviceCollection.AddSingleton<ThemeService>();
        serviceCollection.AddSingleton<MotionPreferences>();
        serviceCollection.AddSingleton<PrivacyMaskService>();
        serviceCollection.AddSingleton<DialogService>();
        serviceCollection.AddSingleton<ToastNotificationService>();
        serviceCollection.AddSingleton<WindowBreakpointService>();
        serviceCollection.AddSingleton<DirtyStateService>();
        serviceCollection.AddSingleton<InactivityLockService>();
        serviceCollection.AddTransient<AppLockViewModel>();
        serviceCollection.AddTransient<AccountsViewModel>();
        serviceCollection.AddTransient<TransactionsViewModel>();
        serviceCollection.AddTransient<SettingsViewModel>();
        serviceCollection.AddTransient<ImportWizardViewModel>();
        serviceCollection.AddTransient<BudgetsViewModel>();
        serviceCollection.AddTransient<RecurringViewModel>();
        serviceCollection.AddTransient<DebtsViewModel>();
        serviceCollection.AddTransient<AssetsViewModel>();
        serviceCollection.AddTransient<ForecastViewModel>();
        serviceCollection.AddTransient<ReceiptVaultViewModel>();
        serviceCollection.AddTransient<DashboardViewModel>();
        serviceCollection.AddTransient<CategoriesViewModel>();
        serviceCollection.AddTransient<LogsDiagnosticsViewModel>();

        Services = serviceCollection.BuildServiceProvider();
        _logger = Services.GetRequiredService<ILogger<App>>();
    }

    private void RegisterGlobalExceptionHandlers()
    {
        UnhandledException += (_, e) =>
        {
            var correlation = Services.GetService<ICorrelationContext>()?.CorrelationId ?? "unknown";
            _logger?.LogCritical(e.Exception, "Unhandled UI thread exception (cid:{CorrelationId}).", correlation);
            e.Handled = true;
            NotifyUnhandledUiError(correlation);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                _logger?.LogCritical(ex, "Unhandled AppDomain exception (IsTerminating={IsTerminating}).", e.IsTerminating);
            }
            Log.CloseAndFlush();
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _logger?.LogError(e.Exception, "Unobserved background task exception.");
            e.SetObserved();
        };
    }

    private void NotifyUnhandledUiError(string correlationId)
    {
        var window = _mainWindow;
        if (window?.Content?.XamlRoot is not { } xamlRoot)
        {
            return;
        }

        window.DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                var loc = Services.GetService<LocalizationService>();
                var refLabel = loc?.GetString("Error.Internal.ReferenceId", "Reference ID") ?? "Reference ID";
                var dialog = new Microsoft.UI.Xaml.Controls.ContentDialog
                {
                    Title = loc?.GetString("Error.Internal.Unexpected", "Unexpected Error") ?? "Unexpected Error",
                    Content = $"{refLabel}: {correlationId}",
                    CloseButtonText = loc?.GetString("Common.Close", "Close") ?? "Close",
                    XamlRoot = xamlRoot
                };
                DialogService.ApplyObsidianDialogStyle(dialog);
                await dialog.ShowAsync();
            }
            catch
            {
                // Already logged critically; avoid recursive unhandled exception.
            }
        });
    }

    private bool TryAcquireSingleInstanceLock()
    {
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            return false;
        }

        _focusEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, FocusEventName);
        return true;
    }

    private void ListenForFocusRequests()
    {
        if (_focusEvent is null)
        {
            return;
        }

        _focusWaitHandle = ThreadPool.RegisterWaitForSingleObject(
            _focusEvent,
            (_, _) => FocusExistingWindow(),
            state: null,
            millisecondsTimeOutInterval: Timeout.Infinite,
            executeOnlyOnce: false);
    }

    private void FocusExistingWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        _mainWindow.DispatcherQueue.TryEnqueue(() =>
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_mainWindow);
            if (hwnd != IntPtr.Zero)
            {
                ShowWindow(hwnd, SwRestore);
                SetForegroundWindow(hwnd);
            }
        });
    }

    private static void SignalExistingInstance()
    {
        try
        {
            using var existingEvent = EventWaitHandle.OpenExisting(FocusEventName);
            existingEvent.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // Existing instance may still be starting up.
        }
    }

    private void OnMainWindowClosed(object sender, WindowEventArgs args)
    {
        ReleaseSingleInstanceLock();
        Services.Dispose();
        Log.CloseAndFlush();
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
