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

        for (var i = 0; i < items.Count; i++)
        {
            var seg = items[i];
            if (seg.Percent <= 0m)
            {
                continue;
            }

            var colIndex = BarSegmentsGrid.ColumnDefinitions.Count;
            BarSegmentsGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength((double)seg.Percent, GridUnitType.Star)
            });

            var brush = ResolveBrush(seg.BrushKey);
            var bar = new Border
            {
                Background = brush,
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

    private static Brush ResolveBrush(string key)
    {
        if (global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var obj) && obj is Brush b)
        {
            return b;
        }
        return new SolidColorBrush(Microsoft.UI.Colors.SteelBlue);
    }
}
