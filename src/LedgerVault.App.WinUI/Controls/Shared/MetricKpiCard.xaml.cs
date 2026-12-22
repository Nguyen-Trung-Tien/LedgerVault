using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Controls.Shared;

public sealed partial class MetricKpiCard : UserControl
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(MetricKpiCard), new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(MetricKpiCard), new PropertyMetadata("—", OnVisualChanged));

    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(
        nameof(Caption), typeof(string), typeof(MetricKpiCard), new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty BadgeTextProperty = DependencyProperty.Register(
        nameof(BadgeText), typeof(string), typeof(MetricKpiCard), new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(MetricKpiCard), new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty ValueToneProperty = DependencyProperty.Register(
        nameof(ValueTone), typeof(string), typeof(MetricKpiCard), new PropertyMetadata("Primary", OnVisualChanged));

    public MetricKpiCard()
    {
        InitializeComponent();
        SyncVisuals();
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Caption
    {
        get => (string)GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    public string BadgeText
    {
        get => (string)GetValue(BadgeTextProperty);
        set => SetValue(BadgeTextProperty, value);
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Primary | Income | Expense | Warning | Transfer | Signature</summary>
    public string ValueTone
    {
        get => (string)GetValue(ValueToneProperty);
        set => SetValue(ValueToneProperty, value);
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MetricKpiCard card)
        {
            card.SyncVisuals();
        }
    }

    private void SyncVisuals()
    {
        LabelBlock.Text = Label;
        ValueBlock.Text = Value;

        CaptionBlock.Text = Caption;
        CaptionBlock.Visibility = string.IsNullOrWhiteSpace(Caption) ? Visibility.Collapsed : Visibility.Visible;

        BadgeBlock.Text = BadgeText;
        BadgeBorder.Visibility = string.IsNullOrWhiteSpace(BadgeText) ? Visibility.Collapsed : Visibility.Visible;

        IconGlyphBlock.Glyph = Glyph;
        IconBadge.Visibility = string.IsNullOrWhiteSpace(Glyph) ? Visibility.Collapsed : Visibility.Visible;

        var brushKey = ValueTone switch
        {
            "Income" => "Brush.Status.Income",
            "Expense" => "Brush.Status.Expense",
            "Warning" => "Brush.Status.Warning",
            "Transfer" => "Brush.Status.Transfer",
            "Signature" => "Brush.Accent.Signature",
            _ => "Brush.Text.Primary"
        };

        if (global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(brushKey, out var brushObj)
            && brushObj is Brush brush)
        {
            ValueBlock.Foreground = brush;
        }
    }
}
