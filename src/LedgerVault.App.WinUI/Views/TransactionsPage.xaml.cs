using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class TransactionsPage : Page, IPageShortcutTarget
{
    public TransactionsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ICorrelationContext _correlationContext;

    public TransactionsPage()
    {
        ViewModel = App.Services.GetRequiredService<TransactionsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _correlationContext = App.Services.GetRequiredService<ICorrelationContext>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loc.LanguageChanged += OnLanguageChanged;
        ViewModel.ErrorOccurred += OnViewModelErrorOccurred;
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
        _loc.LanguageChanged -= OnLanguageChanged;
        ViewModel.ErrorOccurred -= OnViewModelErrorOccurred;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalizedText);
    }

    private void OnViewModelErrorOccurred(object? sender, AppError error)
    {
        DispatcherQueue.TryEnqueue(() => ErrorStateView.SetError(error, _correlationContext.CorrelationId));
    }

    public void OnFocusSearchShortcut() => SearchBox.Focus(FocusState.Programmatic);
    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();
    public void OnEscapeShortcut() => MasterDetailSplit.CloseDrawer();
    public void OnQuickNewShortcut() => OnNewTransactionClick(this, new RoutedEventArgs());

    private async void OnEntrySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntriesListView.SelectedItem is TransactionListItem item)
        {
            await ViewModel.SelectEntryAsync(item);
            MasterDetailSplit.OpenDrawerIfCompact();
        }
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Transactions.Title", "Sổ giao dịch");
        PageShell.Subtitle = _loc.GetString("Transactions.Subtitle", "Bút toán kép cân bằng (Thu/Chi/Chuyển khoản), đối soát khóa sổ và đảo bút toán.");
        MasterDetailSplit.DrawerTitle = _loc.GetString("Transactions.InspectorTitle", "Chi tiết bút toán");
        InspectorTitleText.Text = _loc.GetString("Transactions.InspectorTitle", "Chi tiết bút toán");
        InspectorEditBtnText.Text = _loc.GetString("Transactions.EditBtn", "Sửa");
        InspectorUnreconcileBtnText.Text = _loc.GetString("Transactions.UnreconcileBtn", "Mở khóa");
        InspectorEmptyHint.Text = _loc.GetString("Transactions.InspectorEmpty", "Chọn một bút toán để kiểm tra các dòng Nợ/Có cân bằng.");
        LinesHeadingText.Text = _loc.GetString("Transactions.LinesHeading", "DÒNG BÚT TOÁN KÉP");
        DoubleLineTotalRule.Label = _loc.GetString("Transactions.TotalRuleLabel", "TỔNG (NỢ = CÓ)");
        ColHeaderTxMain.Text = _loc.GetString("Transactions.ColMain", "GIAO DỊCH · NGÀY · TÀI KHOẢN");
        ColHeaderTxRight.Text = _loc.GetString("Transactions.ColRight", "SỐ TIỀN · THAO TÁC");
        TxPaginationBar.UnitLabel = _loc.GetString("Transactions.PaginationUnit", "giao dịch");
        SearchBox.PlaceholderText = _loc.GetString("Transactions.SearchPlaceholder", "Tìm mô tả hoặc tài khoản...");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Làm mới");
        CalendarFilterText.Text = string.IsNullOrWhiteSpace(ViewModel.SelectedDateFilter)
            ? _loc.GetString("Transactions.CalendarFilter", "Lịch")
            : ViewModel.SelectedDateFilter;
        ClearDateFilterText.Text = _loc.GetString("Transactions.ClearDateFilter", "Bỏ lọc ngày");
        NewEntryText.Text = _loc.GetString("Transactions.NewEntry", "Thêm giao dịch");
        VolumeCard.Label = _loc.GetString("Transactions.VolumeLabel", "TỔNG PHÁT SINH (VND)");
        CountCard.Label = _loc.GetString("Transactions.CountLabel", "SỐ BÚT TOÁN");
        EmptyStateView.Title = _loc.GetString("Transactions.EmptyTitle", "Chưa có giao dịch nào");
        EmptyStateView.Description = _loc.GetString("Transactions.Empty", "Thêm khoản Thu nhập, Chi tiêu hoặc Chuyển khoản đầu tiên của bạn.");
        EmptyStateView.ActionText = _loc.GetString("Transactions.NewEntry", "Thêm giao dịch");
        FilteredEmptyView.Title = _loc.GetString("Transactions.FilteredEmptyTitle", "Không có giao dịch khớp");
        FilteredEmptyView.Description = _loc.GetString("Transactions.FilteredEmpty", "Thử xóa từ khóa hoặc chuyển sang bộ lọc Tất cả.");

        TxFilterBar.SetOptions(
        [
            new("ALL", _loc.GetString("Common.All", "Tất cả")),
            new("STANDARD", _loc.GetString("Transactions.Filter.Standard", "Thu / Chi")),
            new("TRANSFER", _loc.GetString("Transactions.Type.Transfer", "Chuyển khoản")),
            new("POSTED", _loc.GetString("Transactions.Status.Posted", "Đã ghi")),
            new("RECONCILED", _loc.GetString("Transactions.Status.Reconciled", "Đã khóa")),
            new("VOIDED", _loc.GetString("Transactions.Status.Voided", "Đã hủy"))
        ], ViewModel.ActiveFilterKey);
    }

    private void OnFilterKeyChanged(object? sender, string key) => ViewModel.ActiveFilterKey = key;

    private void OnTxCalendarDateSelected(CalendarView sender, CalendarViewSelectedDatesChangedEventArgs args)
    {
        if (args.AddedDates.Count == 0) return;
        var dateStr = args.AddedDates[0].ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        ViewModel.SelectedDateFilter = dateStr;
        CalendarFilterText.Text = dateStr;
        ClearDateFilterButton.Visibility = Visibility.Visible;
        TxCalendarFlyout.Hide();
    }

    private void OnClearDateFilterClick(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectedDateFilter = null;
        TxFilterCalendar.SelectedDates.Clear();
        CalendarFilterText.Text = _loc.GetString("Transactions.CalendarFilter", "Lịch");
        ClearDateFilterButton.Visibility = Visibility.Collapsed;
        TxCalendarFlyout.Hide();
    }
    private void OnPageChanged(object? sender, int page) => ViewModel.SetPage(page);
    private void OnPageSizeChanged(object? sender, int pageSize) => ViewModel.SetPageSize(pageSize);

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.ApplyFilters();
    }

    private async void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            await ViewModel.LoadAsync();
        }
    }

    private async void OnNewTransactionClick(object sender, RoutedEventArgs e)
    {
        var dialog = new QuickTransactionDialog(QuickTransactionMode.Expense)
        {
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
        if (dialog.HasSavedAny)
        {
            await ViewModel.LoadAsync();
        }
    }

    private async void OnReconcileClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TransactionListItem item })
        {
            return;
        }

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Transactions.ReconcileTitle", "Đối soát & khóa sổ?"),
            _loc.GetString("Transactions.ReconcileMessage", "Sau khi khóa, bút toán không thể sửa hoặc hủy trực tiếp (chỉ có thể đảo bút toán)."),
            DialogVariant.Standard);
        if (ok)
        {
            await ViewModel.ReconcileAsync(item);
        }
    }

    private async void OnReverseClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TransactionListItem item })
        {
            return;
        }

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Transactions.ReverseTitle", "Đảo bút toán?"),
            _loc.GetString("Transactions.ReverseMessage", "Hệ thống sẽ tạo một bút toán đối ứng để hoàn tác tự động."),
            DialogVariant.Danger);
        if (ok)
        {
            await ViewModel.ReverseAsync(item);
        }
    }

    private async void OnEditSelectedClick(object sender, RoutedEventArgs e)
    {
        var item = ViewModel.SelectedEntry;
        if (item is null)
        {
            return;
        }

        var dateBox = new TextBox
        {
            Header = _loc.GetString("QuickTx.Date", "Ngày (yyyy-MM-dd)"),
            Text = item.EntryDate
        };
        var descBox = new TextBox
        {
            Header = _loc.GetString("QuickTx.Description", "Diễn giải"),
            Text = item.Description
        };
        var notesBox = new TextBox
        {
            Header = _loc.GetString("QuickTx.Notes", "Ghi chú"),
            Text = item.Notes ?? string.Empty
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 340 };
        panel.Children.Add(dateBox);
        panel.Children.Add(descBox);
        panel.Children.Add(notesBox);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Transactions.EditTitle", "Sửa bút toán"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(descBox.Text))
        {
            await ViewModel.UpdateEntryHeaderAsync(item, dateBox.Text.Trim(), descBox.Text.Trim(), string.IsNullOrWhiteSpace(notesBox.Text) ? null : notesBox.Text.Trim());
        }
    }

    private async void OnUnreconcileSelectedClick(object sender, RoutedEventArgs e)
    {
        var item = ViewModel.SelectedEntry;
        if (item is null)
        {
            return;
        }

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Transactions.UnreconcileTitle", "Mở khóa đối soát?"),
            _loc.GetString("Transactions.UnreconcileMessage", "Bút toán sẽ quay về trạng thái Đã ghi sổ để chỉnh sửa. Thao tác này sẽ được ghi vào Nhật ký kiểm toán."),
            DialogVariant.Alert);
        if (ok)
        {
            await ViewModel.UnreconcileAsync(item);
        }
    }

    private async void OnVoidClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TransactionListItem item })
        {
            return;
        }

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Transactions.VoidTitle", "Hủy bút toán?"),
            _loc.GetString("Transactions.VoidMessage", "Xác nhận hủy bút toán đã ghi này?"),
            DialogVariant.Danger);
        if (ok)
        {
            await ViewModel.VoidAsync(item);
        }
    }
}
