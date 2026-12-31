using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace LedgerVault.App.WinUI.Controls.Charts;

public sealed record ForecastChartPoint(string Label, decimal Balance, string TooltipText);

public sealed partial class ForecastLineChart : UserControl
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<ForecastChartPoint>), typeof(ForecastLineChart),
        new PropertyMetadata(null, OnDataChanged));

    public static readonly DependencyProperty SafetyBufferProperty = DependencyProperty.Register(
        nameof(SafetyBuffer), typeof(decimal), typeof(ForecastLineChart),
        new PropertyMetadata(0m, OnDataChanged));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText), typeof(string), typeof(ForecastLineChart),
        new PropertyMetadata(string.Empty, OnDataChanged));

    public ForecastLineChart()
    {
        InitializeComponent();
    }

    public IReadOnlyList<ForecastChartPoint>? Points
    {
        get => GetValue(PointsProperty) as IReadOnlyList<ForecastChartPoint>;
        set => SetValue(PointsProperty, value);
    }

    public decimal SafetyBuffer
    {
        get => (decimal)GetValue(SafetyBufferProperty);
        set => SetValue(SafetyBufferProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ForecastLineChart chart)
        {
            chart.Render();
        }
    }

    private void OnChartSizeChanged(object sender, SizeChangedEventArgs e) => Render();
    private void OnThemeChanged(FrameworkElement sender, object args) => Render();

    private void Render()
    {
        PlotCanvas.Children.Clear();
        var data = Points;
        var w = PlotCanvas.ActualWidth;
        var h = PlotCanvas.ActualHeight;

        if (data is null || data.Count < 2 || w < 80 || h < 70)
        {
            EmptyHint.Text = string.IsNullOrWhiteSpace(EmptyText)
                ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                    .GetService<Services.LocalizationService>(App.Services)?
                    .GetString("Charts.ForecastEmpty", "Chưa có dữ liệu dự báo.") ?? "Chưa có dữ liệu dự báo."
                : EmptyText;
            EmptyHint.Visibility = data is null || data.Count < 2 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        EmptyHint.Visibility = Visibility.Collapsed;

        var minVal = Math.Min(0m, Math.Min(SafetyBuffer, data.Min(p => p.Balance)));
        var maxVal = Math.Max(SafetyBuffer, data.Max(p => p.Balance));
        var range = maxVal - minVal;
        if (range <= 0m)
        {
            range = 1m;
        }

        const double padLeft = 58;
        const double padRight = 14;
        const double padTop = 14;
        const double padBottom = 26;
        var usableW = Math.Max(1, w - padLeft - padRight);
        var usableH = Math.Max(1, h - padTop - padBottom);

        double MapY(decimal v) => padTop + usableH * (1.0 - (double)((v - minVal) / range));

        var gridBrush = ResolveBrush("Brush.Border.Hairline");
        var brandBrush = ResolveBrush("Brush.Accent.Brand");
        var warnBrush = ResolveBrush("Brush.Status.Warning");
        var dangerBrush = ResolveBrush("Brush.Status.Expense");
        var textBrush = ResolveBrush("Brush.Text.Secondary");

        // Y-axis reference ticks (Max, Mid, Min)
        var yTicks = new[] { maxVal, minVal + range / 2m, minVal };
        foreach (var tickVal in yTicks)
        {
            var ty = MapY(tickVal);
            PlotCanvas.Children.Add(new Line
            {
                X1 = padLeft,
                X2 = w - padRight,
                Y1 = ty,
                Y2 = ty,
                Stroke = gridBrush,
                StrokeThickness = 1,
                Opacity = 0.35
            });

            var yLbl = new TextBlock
            {
                Text = FormatCompactTick(tickVal),
                FontSize = 10,
                Foreground = textBrush,
                Width = padLeft - 8,
                TextAlignment = TextAlignment.Right
            };
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(yLbl, FontNumeralAlignment.Tabular);
            Canvas.SetLeft(yLbl, 2);
            Canvas.SetTop(yLbl, Math.Clamp(ty - 7, 0, Math.Max(0, h - padBottom - 12)));
            PlotCanvas.Children.Add(yLbl);
        }

        // Negative cash zone shading (below 0)
        if (minVal < 0m)
        {
            var zeroY = MapY(0m);
            var dangerZone = new Rectangle
            {
                Width = usableW,
                Height = Math.Max(0, padTop + usableH - zeroY),
                Fill = dangerBrush,
                Opacity = 0.12
            };
            Canvas.SetLeft(dangerZone, padLeft);
            Canvas.SetTop(dangerZone, zeroY);
            PlotCanvas.Children.Add(dangerZone);
        }

        // Baseline & zero line
        PlotCanvas.Children.Add(new Line
        {
            X1 = padLeft,
            X2 = w - padRight,
            Y1 = MapY(0m),
            Y2 = MapY(0m),
            Stroke = gridBrush,
            StrokeThickness = 1
        });

        // Safety buffer dashed line
        if (SafetyBuffer > 0m)
        {
            var bufY = MapY(SafetyBuffer);
            PlotCanvas.Children.Add(new Line
            {
                X1 = padLeft,
                X2 = w - padRight,
                Y1 = bufY,
                Y2 = bufY,
                Stroke = warnBrush,
                StrokeThickness = 1.25,
                StrokeDashArray = [4, 3]
            });
        }

        var linePts = new PointCollection();
        for (var i = 0; i < data.Count; i++)
        {
            var x = padLeft + usableW * i / (data.Count - 1);
            var y = MapY(data[i].Balance);
            linePts.Add(new Point(x, y));
        }

        PlotCanvas.Children.Add(new Polyline
        {
            Points = linePts,
            Stroke = brandBrush,
            StrokeThickness = 2.25,
            StrokeLineJoin = PenLineJoin.Round
        });

        for (var i = 0; i < data.Count; i++)
        {
            var pt = linePts[i];
            var isNegative = data[i].Balance < 0m;
            var isBelowBuffer = data[i].Balance < SafetyBuffer;
            var dotBrush = isNegative ? dangerBrush : isBelowBuffer ? warnBrush : brandBrush;

            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = dotBrush,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(dot, pt.X - 4);
            Canvas.SetTop(dot, pt.Y - 4);
            PlotCanvas.Children.Add(dot);

            // Expanded 20x20 transparent hit target so hovering data points is effortless
            var hitTarget = new Ellipse
            {
                Width = 20,
                Height = 20,
                Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
            };
            ToolTipService.SetToolTip(hitTarget, data[i].TooltipText);
            Canvas.SetLeft(hitTarget, pt.X - 10);
            Canvas.SetTop(hitTarget, pt.Y - 10);
            PlotCanvas.Children.Add(hitTarget);

            if (data.Count <= 7 || i % 2 == 0 || i == data.Count - 1)
            {
                var lbl = new TextBlock
                {
                    Text = data[i].Label,
                    FontSize = 10.5,
                    Foreground = textBrush
                };
                Canvas.SetLeft(lbl, Math.Clamp(pt.X - 18, padLeft, w - padRight - 36));
                Canvas.SetTop(lbl, padTop + usableH + 6);
                PlotCanvas.Children.Add(lbl);
            }
        }
    }

    private static string FormatCompactTick(decimal value)
    {
        var abs = Math.Abs(value);
        var sign = value < 0m ? "-" : string.Empty;
        if (abs >= 1_000_000_000m) return $"{sign}{abs / 1_000_000_000m:0.#}B";
        if (abs >= 1_000_000m) return $"{sign}{abs / 1_000_000m:0.#}M";
        if (abs >= 1_000m) return $"{sign}{abs / 1_000m:0.#}K";
        return $"{sign}{abs:0}";
    }

    private Brush ResolveBrush(string key) =>
        Services.ThemeService.ResolveBrush(key, this) ?? new SolidColorBrush(Microsoft.UI.Colors.SteelBlue);
}
