using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Controls.Layout;

[ContentProperty(Name = nameof(Body))]
public sealed partial class AdaptivePageShell : UserControl
{
    private const double UltraCompactWidthThreshold = 700.0;
    private const double CompactWidthThreshold = 960.0;

    private readonly List<AsymmetricSplitView> _trackedSplits = [];
    private bool _isStackedFallbackActive;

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

    public static readonly DependencyProperty AllowStackedFallbackScrollProperty = DependencyProperty.Register(
        nameof(AllowStackedFallbackScroll), typeof(bool), typeof(AdaptivePageShell), new PropertyMetadata(true, OnModeChanged));

    public static readonly DependencyProperty ShowHeaderProperty = DependencyProperty.Register(
        nameof(ShowHeader), typeof(bool), typeof(AdaptivePageShell), new PropertyMetadata(true, OnHeaderPropertyChanged));

    public static readonly DependencyProperty CompactPaddingProperty = DependencyProperty.Register(
        nameof(CompactPadding), typeof(bool), typeof(AdaptivePageShell), new PropertyMetadata(false, OnHeaderPropertyChanged));

    public AdaptivePageShell()
    {
        InitializeComponent();
        Loaded += OnShellLoaded;
        Unloaded += OnShellUnloaded;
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

    /// <summary>
    /// When true (default), a FillViewport page automatically falls back to outer scrolling
    /// if any nested AsymmetricSplitView collapses into StackVertically mode.
    /// </summary>
    public bool AllowStackedFallbackScroll
    {
        get => (bool)GetValue(AllowStackedFallbackScrollProperty);
        set => SetValue(AllowStackedFallbackScrollProperty, value);
    }

    public bool ShowHeader
    {
        get => (bool)GetValue(ShowHeaderProperty);
        set => SetValue(ShowHeaderProperty, value);
    }

    public bool CompactPadding
    {
        get => (bool)GetValue(CompactPaddingProperty);
        set => SetValue(CompactPaddingProperty, value);
    }

    private bool EffectiveFillViewport => FillViewport && !(AllowStackedFallbackScroll && _isStackedFallbackActive);

    public void RegisterSplitView(AsymmetricSplitView split)
    {
        if (!_trackedSplits.Contains(split))
        {
            _trackedSplits.Add(split);
            split.StackedLayoutChanged += OnSplitStackedChanged;
            ReevaluateStackedFallback();
        }
    }

    private void OnShellLoaded(object sender, RoutedEventArgs e)
    {
        DiscoverNestedSplitViews(this);
        ReevaluateStackedFallback();
        ApplyPadding(ActualWidth);
    }

    private void OnShellUnloaded(object sender, RoutedEventArgs e)
    {
        foreach (var split in _trackedSplits)
        {
            split.StackedLayoutChanged -= OnSplitStackedChanged;
        }
        _trackedSplits.Clear();
    }

    private void DiscoverNestedSplitViews(DependencyObject root)
    {
        if (root is AsymmetricSplitView split)
        {
            if (!_trackedSplits.Contains(split))
            {
                _trackedSplits.Add(split);
                split.StackedLayoutChanged += OnSplitStackedChanged;
            }
            return;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            DiscoverNestedSplitViews(VisualTreeHelper.GetChild(root, i));
        }
    }

    private void OnSplitStackedChanged(object? sender, bool isStacked)
    {
        ReevaluateStackedFallback();
    }

    private void ReevaluateStackedFallback()
    {
        var anyStacked = _trackedSplits.Any(s => s.IsStackedVertically);
        if (_isStackedFallbackActive != anyStacked)
        {
            _isStackedFallbackActive = anyStacked;
            SyncSlots();
        }
    }

    private void OnShellSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyPadding(e.NewSize.Width);
        if (FillViewport && AllowStackedFallbackScroll)
        {
            DiscoverNestedSplitViews(this);
            ReevaluateStackedFallback();
        }
    }

    private void ApplyPadding(double w)
    {
        Thickness pad;
        double spacing;
        if (CompactPadding)
        {
            pad = new Thickness(0, 4, 0, 0);
            spacing = 8.0;
        }
        else
        {
            pad = w < UltraCompactWidthThreshold
                ? new Thickness(10)
                : (w < CompactWidthThreshold ? new Thickness(12, 10, 12, 12) : new Thickness(16, 12, 16, 12));
            spacing = w < UltraCompactWidthThreshold ? 8.0 : 10.0;
        }

        ScrollInnerGrid.Padding = pad;
        ScrollInnerGrid.RowSpacing = spacing;
        ViewportGrid.Padding = pad;
        ViewportGrid.RowSpacing = spacing;
    }

    private static void OnHeaderPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AdaptivePageShell shell)
        {
            shell.ApplyPadding(shell.ActualWidth);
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
        var fill = EffectiveFillViewport;
        var activeHeader = fill ? ViewportHeader : ScrollHeader;
        var inactiveHeader = fill ? ScrollHeader : ViewportHeader;

        inactiveHeader.Actions = null;
        inactiveHeader.Visibility = Visibility.Collapsed;

        activeHeader.Visibility = Visibility.Visible;
        activeHeader.ShowTitleBlock = ShowHeader;
        activeHeader.Title = Title;
        activeHeader.Subtitle = Subtitle;
        activeHeader.Actions = HeaderActions;
    }

    private void SyncSlots()
    {
        var fill = EffectiveFillViewport;
        MainScrollViewer.Visibility = fill ? Visibility.Collapsed : Visibility.Visible;
        ViewportGrid.Visibility = fill ? Visibility.Visible : Visibility.Collapsed;

        if (fill)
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
