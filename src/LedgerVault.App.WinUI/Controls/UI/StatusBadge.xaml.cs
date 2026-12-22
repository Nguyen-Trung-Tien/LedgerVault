using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Controls.UI;

public enum BadgeTone
{
    Brass,
    Income,
    Expense,
    Warning,
    Transfer
}

/// <summary>
/// Theme-synchronized status badge (Radius.XS, 0 emoji, Fluent icon optional).
/// </summary>
public sealed partial class StatusBadge : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StatusBadge), new PropertyMetadata(string.Empty, OnPropertyChanged));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(StatusBadge), new PropertyMetadata(string.Empty, OnPropertyChanged));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(BadgeTone), typeof(StatusBadge), new PropertyMetadata(BadgeTone.Brass, OnPropertyChanged));

    public StatusBadge()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => ApplyVisuals();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public BadgeTone Tone
    {
        get => (BadgeTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatusBadge badge)
        {
            badge.ApplyVisuals();
        }
    }

    private void ApplyVisuals()
    {
        BadgeText.Text = Text;
        BadgeIcon.Glyph = Glyph;
        BadgeIcon.Visibility = string.IsNullOrEmpty(Glyph) ? Visibility.Collapsed : Visibility.Visible;

        var (bgKey, fgKey) = Tone switch
        {
            BadgeTone.Income => ("Brush.Badge.IncomeBg", "Brush.Status.Income"),
            BadgeTone.Expense => ("Brush.Badge.ExpenseBg", "Brush.Status.Expense"),
            BadgeTone.Warning => ("Brush.Badge.WarningBg", "Brush.Status.Warning"),
            BadgeTone.Transfer => ("Brush.Badge.TransferBg", "Brush.Status.Transfer"),
            _ => ("Brush.Badge.BrassBg", "Brush.Accent.Signature")
        };

        var resources = global::Microsoft.UI.Xaml.Application.Current.Resources;
        if (resources.TryGetValue(bgKey, out var bgObj) && bgObj is Brush bgBrush)
        {
            BadgeBorder.Background = bgBrush;
        }

        if (resources.TryGetValue(fgKey, out var fgObj) && fgObj is Brush fgBrush)
        {
            BadgeText.Foreground = fgBrush;
            BadgeIcon.Foreground = fgBrush;
        }
    }
}
