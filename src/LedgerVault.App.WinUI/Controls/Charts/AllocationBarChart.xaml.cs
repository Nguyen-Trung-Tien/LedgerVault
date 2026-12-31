using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace LedgerVault.App.WinUI.Controls.Charts;

public sealed record AllocationSegment(string Label, decimal Percent, string FormattedAmount, string BrushKey);

public sealed partial class AllocationBarChart : UserControl
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<AllocationSegment>), typeof(AllocationBarChart),
        new PropertyMetadata(null, OnSegmentsChanged));

    public AllocationBarChart()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => Render();
    }

    public IReadOnlyList<AllocationSegment>? Segments
    {
        get => GetValue(SegmentsProperty) as IReadOnlyList<AllocationSegment>;
        set => SetValue(SegmentsProperty, value);
    }

    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AllocationBarChart chart)
        {
            chart.Render();
        }
    }

    private void Render()
    {
        BarSegmentsGrid.Children.Clear();
        BarSegmentsGrid.ColumnDefinitions.Clear();
        LegendPanel.Children.Clear();

        var items = Segments;
        if (items is null || items.Count == 0)
        {
            return;
        }

        var positiveItems = items.Where(s => s.Percent > 0m).ToList();
        for (var i = 0; i < positiveItems.Count; i++)
        {
            var seg = positiveItems[i];
            var colIndex = BarSegmentsGrid.ColumnDefinitions.Count;
            BarSegmentsGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength((double)seg.Percent, GridUnitType.Star)
            });

            var isFirst = i == 0;
            var isLast = i == positiveItems.Count - 1;
            var radius = (isFirst, isLast) switch
            {
                (true, true) => new CornerRadius(3),
                (true, false) => new CornerRadius(3, 0, 0, 3),
                (false, true) => new CornerRadius(0, 3, 3, 0),
                _ => new CornerRadius(0)
            };

            var brush = ResolveBrush(seg.BrushKey);
            var bar = new Border
            {
                Background = brush,
                CornerRadius = radius,
                Margin = colIndex > 0 ? new Thickness(1, 0, 0, 0) : new Thickness(0)
            };
            ToolTipService.SetToolTip(bar, $"{seg.Label}: {seg.Percent:0.0}% ({seg.FormattedAmount})");
            Grid.SetColumn(bar, colIndex);
            BarSegmentsGrid.Children.Add(bar);

            var legendItem = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center
            };
            legendItem.Children.Add(new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = brush,
                VerticalAlignment = VerticalAlignment.Center
            });
            var legendLabel = new TextBlock
            {
                Text = $"{seg.Label} {seg.Percent:0.0}%",
                FontSize = 11.5,
                Foreground = ResolveBrush("Brush.Text.Secondary")
            };
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(legendLabel, FontNumeralAlignment.Tabular);
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralStyle(legendLabel, FontNumeralStyle.Lining);
            legendItem.Children.Add(legendLabel);
            LegendPanel.Children.Add(legendItem);
        }
    }

    private Brush ResolveBrush(string key) =>
        Services.ThemeService.ResolveBrush(key, this) ?? new SolidColorBrush(Microsoft.UI.Colors.SteelBlue);
}
