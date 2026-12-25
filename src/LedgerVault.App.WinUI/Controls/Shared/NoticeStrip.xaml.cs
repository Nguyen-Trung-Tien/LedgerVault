using LedgerVault.App.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.Shared;

public enum NoticeSeverity
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// Slim Obsidian Vault inline contextual callout strip replacing default WinUI 3 InfoBar.
/// Uses semantic left accent bar, tactile Fluent icon pill, and ThemeResource surfaces.
/// </summary>
public sealed partial class NoticeStrip : UserControl
{
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(NoticeStrip), new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty SeverityProperty = DependencyProperty.Register(
        nameof(Severity), typeof(NoticeSeverity), typeof(NoticeStrip), new PropertyMetadata(NoticeSeverity.Info, OnVisualPropertyChanged));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(NoticeStrip), new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message), typeof(string), typeof(NoticeStrip), new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsClosableProperty = DependencyProperty.Register(
        nameof(IsClosable), typeof(bool), typeof(NoticeStrip), new PropertyMetadata(false, OnVisualPropertyChanged));

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public NoticeSeverity Severity
    {
        get => (NoticeSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public bool IsClosable
    {
        get => (bool)GetValue(IsClosableProperty);
        set => SetValue(IsClosableProperty, value);
    }

    public NoticeStrip()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyVisualState();
        ActualThemeChanged += (_, _) => ApplyVisualState();
        ApplyVisualState();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NoticeStrip strip)
        {
            strip.ApplyVisualState();
        }
    }

    private void ApplyVisualState()
    {
        Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;

        var hasTitle = !string.IsNullOrWhiteSpace(Title);
        var hasMessage = !string.IsNullOrWhiteSpace(Message);
        TitleText.Text = Title ?? string.Empty;
        TitleText.Visibility = hasTitle ? Visibility.Visible : Visibility.Collapsed;

        MessageText.Text = Message ?? string.Empty;
        MessageText.Visibility = hasMessage ? Visibility.Visible : Visibility.Collapsed;
        MessageText.Foreground = ThemeService.ResolveBrush(
            hasTitle ? "Brush.Text.Secondary" : "Brush.Text.Primary",
            ActualTheme);

        CloseButton.Visibility = IsClosable ? Visibility.Visible : Visibility.Collapsed;

        var (accentKey, badgeBgKey, glyph) = Severity switch
        {
            NoticeSeverity.Success => ("Brush.Status.Income", "Brush.Badge.IncomeBg", "\uE73E"),
            NoticeSeverity.Warning => ("Brush.Status.Warning", "Brush.Badge.WarningBg", "\uE7BA"),
            NoticeSeverity.Error => ("Brush.Status.Expense", "Brush.Badge.ExpenseBg", "\uEA39"),
            _ => ("Brush.Accent.Brand", "Brush.Badge.TransferBg", "\uE946")
        };

        var accentBrush = ThemeService.ResolveBrush(accentKey, ActualTheme);
        AccentStrip.Background = accentBrush;
        IconBadge.Background = ThemeService.ResolveBrush(badgeBgKey, ActualTheme);
        SeverityIcon.Glyph = glyph;
        SeverityIcon.Foreground = accentBrush;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        IsOpen = false;
    }
}
