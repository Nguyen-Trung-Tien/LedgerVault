using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace LedgerVault.App.WinUI.Controls.Charts;

public sealed partial class SparklineChart : UserControl
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<decimal>), typeof(SparklineChart),
        new PropertyMetadata(null, OnDataChanged));

    public static readonly DependencyProperty StrokeBrushKeyProperty = DependencyProperty.Register(
        nameof(StrokeBrushKey), typeof(string), typeof(SparklineChart),
        new PropertyMetadata("Brush.Accent.Signature", OnDataChanged));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText), typeof(string), typeof(SparklineChart),
        new PropertyMetadata("—", OnDataChanged));

    public SparklineChart()
    {
        InitializeComponent();
    }

    public IReadOnlyList<decimal>? Values
    {
        get => GetValue(ValuesProperty) as IReadOnlyList<decimal>;
        set => SetValue(ValuesProperty, value);
    }

    public string StrokeBrushKey
    {
        get => (string)GetValue(StrokeBrushKeyProperty);
        set => SetValue(StrokeBrushKeyProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SparklineChart chart)
        {
            chart.Render();
        }
    }

    private void OnChartSizeChanged(object sender, SizeChangedEventArgs e) => Render();
    private void OnThemeChanged(FrameworkElement sender, object args) => Render();

    private void Render()
    {
        PlotCanvas.Children.Clear();
        var data = Values;
        var w = PlotCanvas.ActualWidth;
        var h = PlotCanvas.ActualHeight;

        if (data is null || data.Count < 2 || w < 24 || h < 20)
        {
            EmptyHint.Text = EmptyText;
            EmptyHint.Visibility = data is null || data.Count < 2 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        EmptyHint.Visibility = Visibility.Collapsed;

        var minVal = data.Min();
        var maxVal = data.Max();
        var range = maxVal - minVal;
        if (range == 0m)
        {
            range = 1m;
        }

        const double padX = 6;
        const double padY = 8;
        var usableW = Math.Max(1, w - padX * 2);
        var usableH = Math.Max(1, h - padY * 2);

        var strokeBrush = ResolveBrush(StrokeBrushKey, "Brush.Accent.Signature");
        var points = new PointCollection();
        var areaPoints = new PointCollection { new Point(padX, h - padY) };

        for (var i = 0; i < data.Count; i++)
        {
            var x = padX + usableW * i / (data.Count - 1);
            var normalized = (double)((data[i] - minVal) / range);
            var y = padY + usableH * (1.0 - normalized);
            var pt = new Point(x, y);
            points.Add(pt);
            areaPoints.Add(pt);
        }

        areaPoints.Add(new Point(padX + usableW, h - padY));

        var area = new Polygon
        {
            Points = areaPoints,
            Fill = strokeBrush,
            Opacity = 0.14
        };
        PlotCanvas.Children.Add(area);

        var line = new Polyline
        {
            Points = points,
            Stroke = strokeBrush,
            StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Round
        };
        PlotCanvas.Children.Add(line);

        var last = points[^1];
        var dot = new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = strokeBrush
        };
        Canvas.SetLeft(dot, last.X - 3.5);
        Canvas.SetTop(dot, last.Y - 3.5);
        PlotCanvas.Children.Add(dot);
    }

    private Brush ResolveBrush(string key, string fallbackKey)
    {
        if (global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var b) && b is Brush brush)
        {
            return brush;
        }
        if (global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(fallbackKey, out var fb) && fb is Brush fbrush)
        {
            return fbrush;
        }
        return new SolidColorBrush(Microsoft.UI.Colors.SteelBlue);
    }
}
