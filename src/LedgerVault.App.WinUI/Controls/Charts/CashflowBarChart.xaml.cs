using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace LedgerVault.App.WinUI.Controls.Charts;

public sealed record CashflowChartPoint(string Label, decimal Income, decimal Expense, string TooltipText);

public sealed partial class CashflowBarChart : UserControl
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<CashflowChartPoint>), typeof(CashflowBarChart),
        new PropertyMetadata(null, OnDataChanged));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText), typeof(string), typeof(CashflowBarChart),
        new PropertyMetadata(string.Empty, OnDataChanged));

    public CashflowBarChart()
    {
        InitializeComponent();
    }

    public IReadOnlyList<CashflowChartPoint>? Points
    {
        get => GetValue(PointsProperty) as IReadOnlyList<CashflowChartPoint>;
        set => SetValue(PointsProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CashflowBarChart chart)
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

        if (data is null || data.Count == 0 || w < 60 || h < 60)
        {
            EmptyHint.Text = string.IsNullOrWhiteSpace(EmptyText)
                ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                    .GetService<Services.LocalizationService>(App.Services)?
                    .GetString("Charts.CashflowEmpty", "Chưa có dữ liệu dòng tiền.") ?? "Chưa có dữ liệu dòng tiền."
                : EmptyText;
            EmptyHint.Visibility = data is null || data.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        EmptyHint.Visibility = Visibility.Collapsed;

        var maxVal = data.Max(p => Math.Max(p.Income, p.Expense));
        if (maxVal <= 0m)
        {
            maxVal = 1m;
        }

        const double padLeft = 8;
        const double padRight = 8;
        const double padTop = 12;
        const double padBottom = 26;
        var usableW = Math.Max(1, w - padLeft - padRight);
        var usableH = Math.Max(1, h - padTop - padBottom);

        var gridBrush = ResolveBrush("Brush.Border.Hairline");
        var incomeBrush = ResolveBrush("Brush.Status.Income");
        var expenseBrush = ResolveBrush("Brush.Status.Expense");
        var textBrush = ResolveBrush("Brush.Text.Secondary");

        // 3 horizontal reference grid lines
        for (var g = 0; g <= 2; g++)
        {
            var gy = padTop + usableH * g / 2.0;
            PlotCanvas.Children.Add(new Line
            {
                X1 = padLeft,
                X2 = w - padRight,
                Y1 = gy,
                Y2 = gy,
                Stroke = gridBrush,
                StrokeThickness = 1,
                Opacity = g == 2 ? 0.9 : 0.45
            });
        }

        var groupW = usableW / data.Count;
        var barGap = Math.Max(2, Math.Min(4, groupW * 0.08));
        var barW = Math.Max(4, Math.Min(22, (groupW - barGap * 3) / 2.0));

        for (var i = 0; i < data.Count; i++)
        {
            var item = data[i];
            var centerX = padLeft + groupW * (i + 0.5);

            var incH = Math.Max(item.Income > 0 ? 3 : 0, usableH * (double)(item.Income / maxVal));
            var expH = Math.Max(item.Expense > 0 ? 3 : 0, usableH * (double)(item.Expense / maxVal));

            var incRect = new Rectangle
            {
                Width = barW,
                Height = incH,
                RadiusX = 3,
                RadiusY = 3,
                Fill = incomeBrush
            };
            ToolTipService.SetToolTip(incRect, item.TooltipText);
            Canvas.SetLeft(incRect, centerX - barW - barGap / 2.0);
            Canvas.SetTop(incRect, padTop + usableH - incH);
            PlotCanvas.Children.Add(incRect);

            var expRect = new Rectangle
            {
                Width = barW,
                Height = expH,
                RadiusX = 3,
                RadiusY = 3,
                Fill = expenseBrush
            };
            ToolTipService.SetToolTip(expRect, item.TooltipText);
            Canvas.SetLeft(expRect, centerX + barGap / 2.0);
            Canvas.SetTop(expRect, padTop + usableH - expH);
            PlotCanvas.Children.Add(expRect);

            var label = new TextBlock
            {
                Text = item.Label,
                FontSize = 10.5,
                Foreground = textBrush,
                Width = groupW,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.Clip
            };
            Canvas.SetLeft(label, padLeft + groupW * i);
            Canvas.SetTop(label, padTop + usableH + 6);
            PlotCanvas.Children.Add(label);
        }
    }

    private Brush ResolveBrush(string key) =>
        Services.ThemeService.ResolveBrush(key, this) ?? new SolidColorBrush(Microsoft.UI.Colors.Gray);
}
