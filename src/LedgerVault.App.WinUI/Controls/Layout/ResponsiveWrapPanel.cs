using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.Layout;

/// <summary>
/// Lightweight native WinUI 3 wrapping panel so action toolbars and filter chips
/// flow gracefully onto multiple lines at Narrow (760px) and Compact (1024px) widths
/// without external NuGet dependencies or horizontal overflow.
/// </summary>
public sealed class ResponsiveWrapPanel : Panel
{
    public static readonly DependencyProperty HorizontalSpacingProperty = DependencyProperty.Register(
        nameof(HorizontalSpacing), typeof(double), typeof(ResponsiveWrapPanel),
        new PropertyMetadata(8.0, OnLayoutPropertyChanged));

    public static readonly DependencyProperty VerticalSpacingProperty = DependencyProperty.Register(
        nameof(VerticalSpacing), typeof(double), typeof(ResponsiveWrapPanel),
        new PropertyMetadata(8.0, OnLayoutPropertyChanged));

    public double HorizontalSpacing
    {
        get => (double)GetValue(HorizontalSpacingProperty);
        set => SetValue(HorizontalSpacingProperty, value);
    }

    public double VerticalSpacing
    {
        get => (double)GetValue(VerticalSpacingProperty);
        set => SetValue(VerticalSpacingProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ResponsiveWrapPanel panel)
        {
            panel.InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var maxWidth = double.IsInfinity(availableSize.Width) ? double.MaxValue : availableSize.Width;
        var hSpace = HorizontalSpacing;
        var vSpace = VerticalSpacing;

        double lineWidth = 0;
        double lineHeight = 0;
        double totalWidth = 0;
        double totalHeight = 0;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            child.Measure(new Size(maxWidth, double.PositiveInfinity));
            var desired = child.DesiredSize;

            if (lineWidth > 0 && lineWidth + hSpace + desired.Width > maxWidth)
            {
                totalWidth = Math.Max(totalWidth, lineWidth);
                totalHeight += lineHeight + vSpace;
                lineWidth = desired.Width;
                lineHeight = desired.Height;
            }
            else
            {
                lineWidth = lineWidth > 0 ? lineWidth + hSpace + desired.Width : desired.Width;
                lineHeight = Math.Max(lineHeight, desired.Height);
            }
        }

        totalWidth = Math.Max(totalWidth, lineWidth);
        totalHeight += lineHeight;

        return new Size(
            double.IsInfinity(availableSize.Width) ? totalWidth : Math.Min(totalWidth, availableSize.Width),
            totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var maxWidth = finalSize.Width;
        var hSpace = HorizontalSpacing;
        var vSpace = VerticalSpacing;

        double x = 0;
        double y = 0;
        double lineHeight = 0;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            var desired = child.DesiredSize;
            var childW = Math.Min(desired.Width, maxWidth);

            if (x > 0 && x + hSpace + childW > maxWidth)
            {
                x = 0;
                y += lineHeight + vSpace;
                lineHeight = 0;
            }

            child.Arrange(new Rect(x, y, childW, desired.Height));
            x += childW + hSpace;
            lineHeight = Math.Max(lineHeight, desired.Height);
        }

        return new Size(finalSize.Width, y + lineHeight);
    }
}
