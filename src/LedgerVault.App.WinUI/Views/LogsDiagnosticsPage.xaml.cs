using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class LogsDiagnosticsPage : Page, IPageShortcutTarget
{
    public LogsDiagnosticsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ToastNotificationService _toast;

    public LogsDiagnosticsPage()
    {
        ViewModel = App.Services.GetRequiredService<LogsDiagnosticsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _toast = App.Services.GetRequiredService<ToastNotificationService>();
        InitializeComponent();
        ApplyLocalizedText();
        _loc.LanguageChanged += OnLanguageChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private bool _isEmbedded;

    public void SetEmbeddedMode(bool isEmbedded)
    {
        _isEmbedded = isEmbedded;
        PageShell.CompactPadding = isEmbedded;
        PageShell.ShowHeader = !isEmbedded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string mode && string.Equals(mode, "embedded", StringComparison.OrdinalIgnoreCase))
        {
            SetEmbeddedMode(true);
        }
    }

    public void OnFocusSearchShortcut() => SearchBox.Focus(FocusState.Programmatic);
    public void OnRefreshShortcut() => _ = ViewModel.RefreshAsync();

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        ApplyLocalizedText();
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

    private void OnPageChanged(object? sender, int page) => ViewModel.SetPage(page);

    private void OnPageSizeChanged(object? sender, int pageSize) => ViewModel.SetPageSize(pageSize);

    private void OnCopyAllLogsClick(object sender, RoutedEventArgs e)
    {
        var text = ViewModel.GetExportText();
        if (string.IsNullOrEmpty(text))
        {
            _toast.ShowWarning(_loc.GetString("Logs.EmptyTitle", "Không có log để sao chép."));
            return;
        }

        CopyToClipboard(text);
        _toast.ShowSuccess(_loc.Format("Logs.CopiedCount", "Đã sao chép {0} dòng log vào clipboard.", ViewModel.TotalFilteredCount));
    }

    private void OnCopySingleLogClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string line } && !string.IsNullOrEmpty(line))
        {
            CopyToClipboard(line);
            _toast.ShowSuccess(_loc.GetString("Logs.CopiedLine", "Đã sao chép dòng log."));
        }
    }

    private async void OnExportLogsClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.TotalFilteredCount == 0)
        {
            _toast.ShowWarning(_loc.GetString("Logs.NothingToExport", "Không có dữ liệu log để xuất."));
            return;
        }

        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"ledgervault-logs-{DateTime.Now:yyyyMMdd-HHmmss}"
            };
            picker.FileTypeChoices.Add("Log file", [".log"]);
            picker.FileTypeChoices.Add("Text file", [".txt"]);

            if (MainWindow.CurrentInstance is { } mainWindow)
            {
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(mainWindow));
            }

            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            var count = await ViewModel.ExportLogsToFileAsync(file.Path);
            _toast.ShowSuccess(_loc.Format("Logs.ExportedSuccess", "Đã xuất {0} dòng log ra {1}.", count, file.Name));
        }
        catch (Exception ex)
        {
            _toast.ShowError(_loc.GetString("Logs.ExportFailedTitle", "Xuất log thất bại"), ex.Message);
        }
    }

    private async void OnClearLogsClick(object sender, RoutedEventArgs e)
    {
        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Logs.ClearTitle", "Xóa lịch sử log"),
            _loc.GetString("Logs.ClearConfirm", "Bạn có chắc muốn xóa toàn bộ lịch sử log? Các file log đang sử dụng sẽ được làm trống."),
            DialogVariant.Danger);

        if (!confirmed)
        {
            return;
        }

        var (deleted, truncated) = await ViewModel.ClearLogsAsync();
        _toast.ShowSuccess(_loc.Format("Logs.ClearedSuccess", "Đã dọn lịch sử log ({0} xóa, {1} làm trống).", deleted, truncated));
    }

    private static void CopyToClipboard(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Logs", "Nhật ký & Chẩn đoán");
        SearchBox.PlaceholderText = _loc.GetString("Logs.SearchPlaceholder", "Lọc dòng log...");
        LevelAllItem.Content = _loc.GetString("Logs.LevelAll", "TẤT CẢ");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Làm mới");
        IntegrityButtonText.Text = _loc.GetString("Dashboard.IntegrityCheck", "Kiểm tra DB");
        CopyLogsText.Text = _loc.GetString("Logs.CopyAll", "Copy log");
        ExportLogsText.Text = _loc.GetString("Logs.Export", "Xuất log");
        ClearLogsText.Text = _loc.GetString("Logs.Clear", "Xóa log");
        LogPaginationBar.UnitLabel = _loc.GetString("Logs.PaginationUnit", "dòng log");
        DiagnosticsTitle.Text = _loc.GetString("Logs.RuntimeDiagnostics", "Chẩn đoán hệ thống");
        CorrelationLabel.Text = _loc.GetString("Logs.CorrelationId", "ACTIVE CORRELATION ID");
        RamLabel.Text = _loc.GetString("Logs.WorkingSetRam", "WORKING SET RAM");
        IntegrityLabel.Text = _loc.GetString("Dashboard.Integrity", "DB INTEGRITY");
        PiiLabel.Text = _loc.GetString("Logs.PiiMasking", "PII MASKING");
        PiiValueText.Text = _loc.GetString("Logs.PiiMaskingEnabled", "Đang bật (ẩn khóa, PIN, secret, số tiền)");
        EmptyStateView.Title = _loc.GetString("Logs.EmptyTitle", "Không có dòng log phù hợp");
        EmptyStateView.Description = _loc.GetString("Logs.EmptyDescription", "Thử đổi bộ lọc mức log hoặc từ khóa tìm kiếm.");
    }
}
