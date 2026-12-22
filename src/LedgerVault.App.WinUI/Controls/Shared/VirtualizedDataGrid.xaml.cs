using System.Collections;
using LedgerVault.Application.Common;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.Shared;

public enum DataGridState
{
    Populated,
    Loading,
    Empty,
    FilteredEmpty,
    Error
}

/// <summary>
/// Reusable virtualized data list/grid control supporting UI virtualization (>50 rows),
/// search filter, sort toggle, Skeleton rows, Empty, FilteredEmpty, and Error+Retry states.
/// </summary>
public sealed partial class VirtualizedDataGrid : UserControl
{
    public event EventHandler<string>? SearchQueryChanged;
    public event RoutedEventHandler? SortClicked;
    public event RoutedEventHandler? RetryClicked;
    public event EventHandler<object>? ItemSelected;

    public VirtualizedDataGrid()
    {
        InitializeComponent();
    }

    public DataTemplate? ItemTemplate
    {
        get => DataListView.ItemTemplate;
        set => DataListView.ItemTemplate = value;
    }

    public string SearchPlaceholder
    {
        get => SearchBox.PlaceholderText;
        set => SearchBox.PlaceholderText = value;
    }

    public void FocusSearch() => SearchBox.Focus(FocusState.Programmatic);

    public void SetItems(IEnumerable? items, int totalCount, DataGridState state)
    {
        DataListView.ItemsSource = items;
        CountLabel.Text = totalCount.ToString();
        ApplyState(state);
    }

    public void SetError(AppError error, string correlationId = "")
    {
        ErrorOverlay.SetError(error, correlationId);
        ApplyState(DataGridState.Error);
    }

    public void ConfigureEmpty(string title, string description, string glyph = "\uE8F1")
    {
        EmptyOverlay.Glyph = glyph;
        EmptyOverlay.Title = title;
        EmptyOverlay.Description = description;
    }

    private void ApplyState(DataGridState state)
    {
        DataListView.Visibility = state == DataGridState.Populated ? Visibility.Visible : Visibility.Collapsed;
        LoadingOverlay.Visibility = state == DataGridState.Loading ? Visibility.Visible : Visibility.Collapsed;
        EmptyOverlay.Visibility = state is DataGridState.Empty or DataGridState.FilteredEmpty
            ? Visibility.Visible
            : Visibility.Collapsed;
        ErrorOverlay.Visibility = state == DataGridState.Error ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e) =>
        SearchQueryChanged?.Invoke(this, SearchBox.Text ?? string.Empty);

    private void OnSortClick(object sender, RoutedEventArgs e) => SortClicked?.Invoke(this, e);

    private void OnRetryClick(object sender, RoutedEventArgs e) => RetryClicked?.Invoke(this, e);

    private void OnItemClick(object sender, ItemClickEventArgs e) =>
        ItemSelected?.Invoke(this, e.ClickedItem);
}
