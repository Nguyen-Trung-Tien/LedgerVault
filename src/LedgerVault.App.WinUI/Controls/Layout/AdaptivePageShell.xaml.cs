using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace LedgerVault.App.WinUI.Controls.Layout;

[ContentProperty(Name = nameof(Body))]
public sealed partial class AdaptivePageShell : UserControl
{
    private const double UltraCompactWidthThreshold = 700.0;
    private const double CompactWidthThreshold = 1100.0;

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(AdaptivePageShell), new PropertyMetadata(string.Empty, OnHeaderPropertyChanged));

    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
        nameof(Subtitle), typeof(string), typeof(AdaptivePageShell), new PropertyMetadata(string.Empty, OnHeaderPropertyChanged));

    public static readonly DependencyProperty HeaderActionsProperty = DependencyProperty.Register(
        nameof(HeaderActions), typeof(object), typeof(AdaptivePageShell), new PropertyMetadata(null, OnHeaderPropertyChanged));

    public static readonly DependencyProperty BannersProperty = DependencyProperty.Register(
        nameof(Banners), typeof(object), typeof(AdaptivePageShell), new PropertyMetadata(null, OnSlotPropertyChanged));

    public static readonly DependencyProperty BodyProperty = DependencyProperty.Register(
        nameof(Body), typeof(object), typeof(AdaptivePageShell), new PropertyMetadata(null, OnSlotPropertyChanged));

    public static readonly DependencyProperty FillViewportProperty = DependencyProperty.Register(
        nameof(FillViewport), typeof(bool), typeof(AdaptivePageShell), new PropertyMetadata(false, OnModeChanged));

    public AdaptivePageShell()
    {
        InitializeComponent();
        SyncSlots();
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public object? HeaderActions
    {
        get => GetValue(HeaderActionsProperty);
        set => SetValue(HeaderActionsProperty, value);
    }

    public object? Banners
    {
        get => GetValue(BannersProperty);
        set => SetValue(BannersProperty, value);
    }

    public object? Body
    {
        get => GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    /// <summary>
    /// Set true on pages hosting virtualized ListView/SplitView so the page fills the viewport
    /// directly without nesting a ScrollViewer (prevents double vertical scroll).
    /// </summary>
    public bool FillViewport
    {
        get => (bool)GetValue(FillViewportProperty);
        set => SetValue(FillViewportProperty, value);
    }

    private void OnShellSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var w = e.NewSize.Width;
        var pad = w < UltraCompactWidthThreshold
            ? new Thickness(12)
            : (w < CompactWidthThreshold ? new Thickness(16) : new Thickness(24));
        var spacing = w < UltraCompactWidthThreshold ? 10.0 : (w < CompactWidthThreshold ? 12.0 : 16.0);
        ScrollInnerGrid.Padding = pad;
        ScrollInnerGrid.RowSpacing = spacing;
        ViewportGrid.Padding = pad;
        ViewportGrid.RowSpacing = Math.Min(14.0, spacing);
    }

    private static void OnHeaderPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AdaptivePageShell shell)
        {
            shell.SyncHeaders();
        }
    }

    private static void OnSlotPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AdaptivePageShell shell)
        {
            shell.SyncSlots();
        }
    }

    private static void OnModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AdaptivePageShell shell)
        {
            shell.SyncSlots();
        }
    }

    private void SyncHeaders()
    {
        var activeHeader = FillViewport ? ViewportHeader : ScrollHeader;
        var inactiveHeader = FillViewport ? ScrollHeader : ViewportHeader;

        inactiveHeader.Actions = null;
        activeHeader.Title = Title;
        activeHeader.Subtitle = Subtitle;
        activeHeader.Actions = HeaderActions;
    }

    private void SyncSlots()
    {
        MainScrollViewer.Visibility = FillViewport ? Visibility.Collapsed : Visibility.Visible;
        ViewportGrid.Visibility = FillViewport ? Visibility.Visible : Visibility.Collapsed;

        if (FillViewport)
        {
            ScrollBannerPresenter.Content = null;
            ScrollBodyPresenter.Content = null;
            ViewportBannerPresenter.Content = Banners;
            ViewportBodyPresenter.Content = Body;
        }
        else
        {
            ViewportBannerPresenter.Content = null;
            ViewportBodyPresenter.Content = null;
            ScrollBannerPresenter.Content = Banners;
            ScrollBodyPresenter.Content = Body;
        }

        SyncHeaders();
    }
}
