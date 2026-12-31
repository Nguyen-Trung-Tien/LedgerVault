using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace LedgerVault.App.WinUI.Controls.Layout;

public enum SplitCompactMode
{
    StackVertically,
    OverlayDrawer
}

public sealed partial class AsymmetricSplitView : UserControl
{
    private bool _isCompactLayout;
    private bool _isStackedVertically;

    public static readonly DependencyProperty PrimaryContentProperty = DependencyProperty.Register(
        nameof(PrimaryContent), typeof(object), typeof(AsymmetricSplitView), new PropertyMetadata(null, OnContentChanged));

    public static readonly DependencyProperty SecondaryContentProperty = DependencyProperty.Register(
        nameof(SecondaryContent), typeof(object), typeof(AsymmetricSplitView), new PropertyMetadata(null, OnContentChanged));

    public static readonly DependencyProperty PrimaryStarProperty = DependencyProperty.Register(
        nameof(PrimaryStar), typeof(double), typeof(AsymmetricSplitView), new PropertyMetadata(60.0, OnLayoutPropChanged));

    public static readonly DependencyProperty SecondaryStarProperty = DependencyProperty.Register(
        nameof(SecondaryStar), typeof(double), typeof(AsymmetricSplitView), new PropertyMetadata(40.0, OnLayoutPropChanged));

    public static readonly DependencyProperty CollapseWidthProperty = DependencyProperty.Register(
        nameof(CollapseWidth), typeof(double), typeof(AsymmetricSplitView), new PropertyMetadata(960.0, OnLayoutPropChanged));

    public static readonly DependencyProperty CompactModeProperty = DependencyProperty.Register(
        nameof(CompactMode), typeof(SplitCompactMode), typeof(AsymmetricSplitView), new PropertyMetadata(SplitCompactMode.StackVertically, OnLayoutPropChanged));

    public static readonly DependencyProperty IsDrawerOpenProperty = DependencyProperty.Register(
        nameof(IsDrawerOpen), typeof(bool), typeof(AsymmetricSplitView), new PropertyMetadata(false, OnDrawerStateChanged));

    public static readonly DependencyProperty DrawerTitleProperty = DependencyProperty.Register(
        nameof(DrawerTitle), typeof(string), typeof(AsymmetricSplitView), new PropertyMetadata("Details", OnDrawerTitleChanged));

    public event EventHandler<bool>? DrawerOpenChanged;

    /// <summary>
    /// Raised when the control transitions between side-by-side columns and vertically stacked rows.
    /// Parent AdaptivePageShell instances can subscribe to enable outer scrolling automatically.
    /// </summary>
    public event EventHandler<bool>? StackedLayoutChanged;

    public AsymmetricSplitView()
    {
        InitializeComponent();
        Loaded += OnSplitLoaded;
        ApplyLayout(ActualWidth > 0 ? ActualWidth : 1200);
    }

    private void OnSplitLoaded(object sender, RoutedEventArgs e)
    {
        DependencyObject? cur = this;
        while (cur is not null)
        {
            cur = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(cur);
            if (cur is AdaptivePageShell shell)
            {
                shell.RegisterSplitView(this);
                break;
            }
        }
    }

    public object? PrimaryContent
    {
        get => GetValue(PrimaryContentProperty);
        set => SetValue(PrimaryContentProperty, value);
    }

    public object? SecondaryContent
    {
        get => GetValue(SecondaryContentProperty);
        set => SetValue(SecondaryContentProperty, value);
    }

    public double PrimaryStar
    {
        get => (double)GetValue(PrimaryStarProperty);
        set => SetValue(PrimaryStarProperty, value);
    }

    public double SecondaryStar
    {
        get => (double)GetValue(SecondaryStarProperty);
        set => SetValue(SecondaryStarProperty, value);
    }

    public double CollapseWidth
    {
        get => (double)GetValue(CollapseWidthProperty);
        set => SetValue(CollapseWidthProperty, value);
    }

    public SplitCompactMode CompactMode
    {
        get => (SplitCompactMode)GetValue(CompactModeProperty);
        set => SetValue(CompactModeProperty, value);
    }

    public bool IsDrawerOpen
    {
        get => (bool)GetValue(IsDrawerOpenProperty);
        set => SetValue(IsDrawerOpenProperty, value);
    }

    public string DrawerTitle
    {
        get => (string)GetValue(DrawerTitleProperty);
        set => SetValue(DrawerTitleProperty, value);
    }

    public bool IsCompactActive => _isCompactLayout;

    public bool IsStackedVertically => _isStackedVertically;

    public void OpenDrawerIfCompact()
    {
        if (_isCompactLayout && CompactMode == SplitCompactMode.OverlayDrawer)
        {
            IsDrawerOpen = true;
        }
    }

    public void CloseDrawer()
    {
        if (IsDrawerOpen)
        {
            IsDrawerOpen = false;
        }
    }

    private void OnSplitSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyLayout(e.NewSize.Width);
    }

    private void OnOverlayBackdropTapped(object sender, TappedRoutedEventArgs e)
    {
        IsDrawerOpen = false;
    }

    private void OnCloseDrawerClick(object sender, RoutedEventArgs e)
    {
        IsDrawerOpen = false;
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AsymmetricSplitView view)
        {
            view.PrimaryPresenter.Content = view.PrimaryContent;
            view.SyncSecondaryHost();
        }
    }

    private static void OnLayoutPropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AsymmetricSplitView view)
        {
            view.ApplyLayout(view.ActualWidth > 0 ? view.ActualWidth : 1200);
        }
    }

    private static void OnDrawerStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AsymmetricSplitView view)
        {
            var open = (bool)e.NewValue;
            view.UpdateOverlayVisibility();
            view.DrawerOpenChanged?.Invoke(view, open);
        }
    }

    private static void OnDrawerTitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AsymmetricSplitView view)
        {
            view.DrawerTitleBlock.Text = e.NewValue as string ?? string.Empty;
        }
    }

    private void ApplyLayout(double width)
    {
        _isCompactLayout = width < CollapseWidth;
        var nextStacked = _isCompactLayout && CompactMode == SplitCompactMode.StackVertically;

        if (!_isCompactLayout)
        {
            PrimaryColumn.Width = new GridLength(Math.Max(1, PrimaryStar), GridUnitType.Star);
            SecondaryColumn.Width = new GridLength(Math.Max(1, SecondaryStar), GridUnitType.Star);
            PrimaryRow.Height = new GridLength(1, GridUnitType.Star);
            SecondaryRow.Height = GridLength.Auto;

            Grid.SetRow(SecondaryInlinePresenter, 0);
            Grid.SetColumn(SecondaryInlinePresenter, 1);
            SecondaryInlinePresenter.Visibility = Visibility.Visible;
        }
        else if (CompactMode == SplitCompactMode.StackVertically)
        {
            PrimaryColumn.Width = new GridLength(1, GridUnitType.Star);
            SecondaryColumn.Width = new GridLength(0);
            PrimaryRow.Height = GridLength.Auto;
            SecondaryRow.Height = GridLength.Auto;

            Grid.SetRow(SecondaryInlinePresenter, 1);
            Grid.SetColumn(SecondaryInlinePresenter, 0);
            SecondaryInlinePresenter.Visibility = Visibility.Visible;
        }
        else
        {
            PrimaryColumn.Width = new GridLength(1, GridUnitType.Star);
            SecondaryColumn.Width = new GridLength(0);
            PrimaryRow.Height = new GridLength(1, GridUnitType.Star);
            SecondaryRow.Height = new GridLength(0);

            SecondaryInlinePresenter.Visibility = Visibility.Collapsed;
            var drawerW = Math.Clamp(width - 48, 300, 420);
            OverlayDrawerBorder.Width = drawerW;
        }

        SyncSecondaryHost();
        UpdateOverlayVisibility();

        if (_isStackedVertically != nextStacked)
        {
            _isStackedVertically = nextStacked;
            StackedLayoutChanged?.Invoke(this, _isStackedVertically);
        }
    }

    private void SyncSecondaryHost()
    {
        var useDrawer = _isCompactLayout && CompactMode == SplitCompactMode.OverlayDrawer;
        if (useDrawer)
        {
            SecondaryInlinePresenter.Content = null;
            SecondaryDrawerPresenter.Content = SecondaryContent;
        }
        else
        {
            SecondaryDrawerPresenter.Content = null;
            SecondaryInlinePresenter.Content = SecondaryContent;
        }
    }

    private Control? _previousDrawerFocus;

    private void OnOverlayPreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape && IsDrawerOpen)
        {
            IsDrawerOpen = false;
            e.Handled = true;
        }
    }

    private void UpdateOverlayVisibility()
    {
        var show = _isCompactLayout && CompactMode == SplitCompactMode.OverlayDrawer && IsDrawerOpen;
        var reduced = App.Services.GetService<Services.MotionPreferences>()?.IsReducedMotion ?? false;
        OverlayBackdrop.OpacityTransition = reduced ? null : new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) };
        OverlayDrawerBorder.TranslationTransition = reduced ? null : new Vector3Transition { Duration = TimeSpan.FromMilliseconds(220) };

        if (show)
        {
            if (OverlayHost.Visibility != Visibility.Visible)
            {
                _previousDrawerFocus = XamlRoot is not null
                    ? Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as Control
                    : null;
                OverlayBackdrop.Opacity = reduced ? 1.0 : 0.0;
                OverlayDrawerBorder.Translation = reduced
                    ? new System.Numerics.Vector3(0, 0, 24)
                    : new System.Numerics.Vector3(40, 0, 24);
                OverlayHost.Visibility = Visibility.Visible;
                DispatcherQueue.TryEnqueue(() =>
                {
                    OverlayBackdrop.Opacity = 1.0;
                    OverlayDrawerBorder.Translation = new System.Numerics.Vector3(0, 0, 24);
                    CloseDrawerButton.Focus(FocusState.Programmatic);
                });
            }
        }
        else if (OverlayHost.Visibility == Visibility.Visible)
        {
            OverlayBackdrop.Opacity = 0.0;
            OverlayDrawerBorder.Translation = new System.Numerics.Vector3(40, 0, 24);
            OverlayHost.Visibility = Visibility.Collapsed;
            _previousDrawerFocus?.Focus(FocusState.Programmatic);
            _previousDrawerFocus = null;
        }
    }
}
