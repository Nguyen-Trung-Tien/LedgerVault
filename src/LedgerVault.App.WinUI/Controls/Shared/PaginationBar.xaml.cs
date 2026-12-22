using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.Shared;

/// <summary>
/// Shared responsive pagination bar used across all list/table pages in LedgerVault.
/// Zero layout overflow at 640px+, Obsidian Vault styled, tabular-nums counters, live i18n.
/// </summary>
public sealed partial class PaginationBar : UserControl
{
    private bool _suppressSizeEvent;
    private readonly LocalizationService? _loc;

    public static readonly DependencyProperty CurrentPageProperty = DependencyProperty.Register(
        nameof(CurrentPage), typeof(int), typeof(PaginationBar),
        new PropertyMetadata(1, OnPaginationPropChanged));

    public static readonly DependencyProperty PageSizeProperty = DependencyProperty.Register(
        nameof(PageSize), typeof(int), typeof(PaginationBar),
        new PropertyMetadata(20, OnPageSizePropChanged));

    public static readonly DependencyProperty TotalItemsProperty = DependencyProperty.Register(
        nameof(TotalItems), typeof(int), typeof(PaginationBar),
        new PropertyMetadata(0, OnPaginationPropChanged));

    public static readonly DependencyProperty UnitLabelProperty = DependencyProperty.Register(
        nameof(UnitLabel), typeof(string), typeof(PaginationBar),
        new PropertyMetadata("mục", OnPaginationPropChanged));

    public event EventHandler<int>? PageChanged;
    public event EventHandler<int>? PageSizeChanged;

    public PaginationBar()
    {
        InitializeComponent();
        _loc = App.Services?.GetService<LocalizationService>();
        if (_loc is not null)
        {
            _loc.LanguageChanged += OnLanguageChanged;
            Unloaded += (_, _) => _loc.LanguageChanged -= OnLanguageChanged;
        }
        ApplyLocalization();
        RefreshUi();
    }

    private void OnLanguageChanged(object? sender, string lang)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ApplyLocalization();
            RefreshUi();
        });
    }

    private void ApplyLocalization()
    {
        PerPageLabel.Text = _loc?.GetString("Pagination.PerPage", "Mỗi trang:") ?? "Mỗi trang:";
        ToolTipService.SetToolTip(FirstButton, _loc?.GetString("Pagination.First", "Trang đầu") ?? "Trang đầu");
        ToolTipService.SetToolTip(PrevButton, _loc?.GetString("Pagination.Prev", "Trang trước") ?? "Trang trước");
        ToolTipService.SetToolTip(NextButton, _loc?.GetString("Pagination.Next", "Trang sau") ?? "Trang sau");
        ToolTipService.SetToolTip(LastButton, _loc?.GetString("Pagination.Last", "Trang cuối") ?? "Trang cuối");
    }

    public int CurrentPage
    {
        get => (int)GetValue(CurrentPageProperty);
        set => SetValue(CurrentPageProperty, Math.Max(1, value));
    }

    public int PageSize
    {
        get => (int)GetValue(PageSizeProperty);
        set => SetValue(PageSizeProperty, Math.Max(1, value));
    }

    public int TotalItems
    {
        get => (int)GetValue(TotalItemsProperty);
        set => SetValue(TotalItemsProperty, Math.Max(0, value));
    }

    public string UnitLabel
    {
        get => (string)GetValue(UnitLabelProperty);
        set => SetValue(UnitLabelProperty, value);
    }

    public int TotalPages => TotalItems <= 0 ? 1 : (int)Math.Ceiling(TotalItems / (double)Math.Max(1, PageSize));

    public static IReadOnlyList<T> Slice<T>(IReadOnlyList<T> source, int currentPage, int pageSize, out int clampedPage, out int totalPages)
    {
        var safeSize = Math.Max(1, pageSize);
        totalPages = source.Count <= 0 ? 1 : (int)Math.Ceiling(source.Count / (double)safeSize);
        clampedPage = Math.Clamp(currentPage, 1, totalPages);
        if (source.Count == 0)
        {
            return [];
        }

        var skip = (clampedPage - 1) * safeSize;
        return source.Skip(skip).Take(safeSize).ToList();
    }

    private static void OnPaginationPropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PaginationBar bar)
        {
            bar.RefreshUi();
        }
    }

    private static void OnPageSizePropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PaginationBar bar)
        {
            bar.SyncPageSizeCombo();
            bar.RefreshUi();
        }
    }

    private void SyncPageSizeCombo()
    {
        _suppressSizeEvent = true;
        try
        {
            var target = PageSize.ToString();
            foreach (var item in PageSizeCombo.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Tag as string, target, StringComparison.Ordinal))
                {
                    PageSizeCombo.SelectedItem = item;
                    return;
                }
            }
        }
        finally
        {
            _suppressSizeEvent = false;
        }
    }

    private void RefreshUi()
    {
        BarBorder.Visibility = TotalItems > 0 ? Visibility.Visible : Visibility.Collapsed;
        var pages = TotalPages;
        var page = Math.Clamp(CurrentPage, 1, pages);
        var start = TotalItems == 0 ? 0 : (page - 1) * PageSize + 1;
        var end = Math.Min(TotalItems, page * PageSize);

        SummaryText.Text = $"{start}–{end} / {TotalItems} {UnitLabel}";
        PageIndicatorText.Text = $"{page} / {pages}";

        FirstButton.IsEnabled = page > 1;
        PrevButton.IsEnabled = page > 1;
        NextButton.IsEnabled = page < pages;
        LastButton.IsEnabled = page < pages;
    }

    private void OnPageSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSizeEvent || PageSizeCombo.SelectedItem is not ComboBoxItem { Tag: string tag } || !int.TryParse(tag, out var newSize))
        {
            return;
        }

        if (newSize == PageSize)
        {
            return;
        }

        PageSize = newSize;
        CurrentPage = 1;
        PageSizeChanged?.Invoke(this, newSize);
        PageChanged?.Invoke(this, 1);
    }

    private void NavigateTo(int page)
    {
        var clamped = Math.Clamp(page, 1, TotalPages);
        if (clamped == CurrentPage)
        {
            return;
        }

        CurrentPage = clamped;
        PageChanged?.Invoke(this, clamped);
    }

    private void OnFirstClick(object sender, RoutedEventArgs e) => NavigateTo(1);
    private void OnPrevClick(object sender, RoutedEventArgs e) => NavigateTo(CurrentPage - 1);
    private void OnNextClick(object sender, RoutedEventArgs e) => NavigateTo(CurrentPage + 1);
    private void OnLastClick(object sender, RoutedEventArgs e) => NavigateTo(TotalPages);
}
