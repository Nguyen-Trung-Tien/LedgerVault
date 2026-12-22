using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class LogsDiagnosticsPage : Page, IPageShortcutTarget
{
    public LogsDiagnosticsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;

    public LogsDiagnosticsPage()
    {
        ViewModel = App.Services.GetRequiredService<LogsDiagnosticsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        InitializeComponent();
        ApplyLocalizedText();
        _loc.LanguageChanged += OnLanguageChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void OnFocusSearchShortcut() => SearchBox.Focus(FocusState.Programmatic);
    public void OnRefreshShortcut() => _ = ViewModel.RefreshAsync();

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        _loc.LanguageChanged -= OnLanguageChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.RefreshAsync();
        PageShell.Subtitle = ViewModel.LogsDirectory;
    }

    private void OnLevelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LevelCombo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            ViewModel.LevelFilter = tag;
        }
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Logs", "Logs & Diagnostics");
        SearchBox.PlaceholderText = _loc.GetString("Logs.SearchPlaceholder", "Filter log entries...");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Refresh");
        IntegrityButtonText.Text = _loc.GetString("Dashboard.IntegrityCheck", "Verify DB");
        DiagnosticsTitle.Text = _loc.GetString("Logs.RuntimeDiagnostics", "Runtime Diagnostics");
        CorrelationLabel.Text = _loc.GetString("Logs.CorrelationId", "ACTIVE CORRELATION ID");
        RamLabel.Text = _loc.GetString("Logs.WorkingSetRam", "WORKING SET RAM");
        IntegrityLabel.Text = _loc.GetString("Dashboard.Integrity", "DB INTEGRITY");
        PiiLabel.Text = _loc.GetString("Logs.PiiMasking", "PII MASKING");
        PiiValueText.Text = _loc.GetString("Logs.PiiMaskingEnabled", "Enabled (keys, PIN, secrets, amounts redacted)");
        EmptyStateView.Title = _loc.GetString("Logs.EmptyTitle", "No matching log entries");
        EmptyStateView.Description = _loc.GetString("Logs.EmptyDescription", "Try changing the log level filter or search keyword.");
    }
}
