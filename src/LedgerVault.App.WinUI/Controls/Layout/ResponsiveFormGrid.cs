using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace LedgerVault.App.WinUI.Controls.Layout;

/// <summary>
/// Responsive multi-column form grid that automatically collapses to 1 column below CollapseWidth.
/// Eliminates cramped side-by-side inputs on 640px-900px windows.
/// </summary>
public sealed class ResponsiveFormGrid : Panel
{
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(ResponsiveFormGrid),
        new PropertyMetadata(2, OnLayoutPropertyChanged));

    public static readonly DependencyProperty CollapseWidthProperty = DependencyProperty.Register(
        nameof(CollapseWidth), typeof(double), typeof(ResponsiveFormGrid),
        new PropertyMetadata(560.0, OnLayoutPropertyChanged));

    public static readonly DependencyProperty ColumnSpacingProperty = DependencyProperty.Register(
        nameof(ColumnSpacing), typeof(double), typeof(ResponsiveFormGrid),
        new PropertyMetadata(12.0, OnLayoutPropertyChanged));

    public static readonly DependencyProperty RowSpacingProperty = DependencyProperty.Register(
        nameof(RowSpacing), typeof(double), typeof(ResponsiveFormGrid),
        new PropertyMetadata(12.0, OnLayoutPropertyChanged));

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, Math.Max(1, value));
    }

    public double CollapseWidth
    {
        get => (double)GetValue(CollapseWidthProperty);
        set => SetValue(CollapseWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => (double)GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ResponsiveFormGrid grid)
        {
            grid.InvalidateMeasure();
            grid.InvalidateArrange();
        }
    }

    private int ResolveColumnCount(double availableWidth)
    {
        if (double.IsInfinity(availableWidth) || availableWidth <= 0)
        {
            return Math.Max(1, Columns);
        }

        if (availableWidth < CollapseWidth)
        {
            return 1;
        }

        if (Columns >= 3 && availableWidth < CollapseWidth * 1.45)
        {
            return 2;
        }

        return Math.Max(1, Columns);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = Children.Where(c => c.Visibility == Visibility.Visible).ToList();
        if (visible.Count == 0)
        {
            return new Size(0, 0);
        }

        var cols = ResolveColumnCount(availableSize.Width);
        var width = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width;
        var cellWidth = Math.Max(1, (width - ColumnSpacing * (cols - 1)) / cols);

        double totalHeight = 0;
        for (int i = 0; i < visible.Count; i += cols)
        {
            double rowHeight = 0;
            int count = Math.Min(cols, visible.Count - i);
            for (int c = 0; c < count; c++)
            {
                var child = visible[i + c];
                child.Measure(new Size(cellWidth, availableSize.Height));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }

            totalHeight += rowHeight;
            if (i + cols < visible.Count)
            {
                totalHeight += RowSpacing;
            }
        }

        return new Size(width, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = Children.Where(c => c.Visibility == Visibility.Visible).ToList();
        if (visible.Count == 0)
        {
            return finalSize;
        }

        var cols = ResolveColumnCount(finalSize.Width);
        var cellWidth = Math.Max(1, (finalSize.Width - ColumnSpacing * (cols - 1)) / cols);

        double y = 0;
        for (int i = 0; i < visible.Count; i += cols)
        {
            double rowHeight = 0;
            int count = Math.Min(cols, visible.Count - i);
            for (int c = 0; c < count; c++)
            {
                rowHeight = Math.Max(rowHeight, visible[i + c].DesiredSize.Height);
            }

            for (int c = 0; c < count; c++)
            {
                double x = c * (cellWidth + ColumnSpacing);
                visible[i + c].Arrange(new Rect(x, y, cellWidth, rowHeight));
            }

            y += rowHeight + RowSpacing;
        }

        return finalSize;
    }
}
