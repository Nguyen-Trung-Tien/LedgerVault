using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.Shared;

public sealed partial class PageHeader : UserControl
{
    private const double StackThreshold = 820.0;
    private bool _isStacked;

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(PageHeader), new PropertyMetadata(string.Empty, OnTitleChanged));

    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
        nameof(Subtitle), typeof(string), typeof(PageHeader), new PropertyMetadata(string.Empty, OnSubtitleChanged));

    public static readonly DependencyProperty ActionsProperty = DependencyProperty.Register(
        nameof(Actions), typeof(object), typeof(PageHeader), new PropertyMetadata(null, OnActionsChanged));

    public static readonly DependencyProperty ShowTitleBlockProperty = DependencyProperty.Register(
        nameof(ShowTitleBlock), typeof(bool), typeof(PageHeader), new PropertyMetadata(true, OnShowTitleBlockChanged));

    public PageHeader()
    {
        InitializeComponent();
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

    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    public bool ShowTitleBlock
    {
        get => (bool)GetValue(ShowTitleBlockProperty);
        set => SetValue(ShowTitleBlockProperty, value);
    }

    private void OnHeaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var shouldStack = e.NewSize.Width < StackThreshold;
        if (shouldStack == _isStacked)
        {
            return;
        }

        _isStacked = shouldStack;
        if (shouldStack)
        {
            Grid.SetRow(ActionsPresenter, 1);
            Grid.SetColumn(ActionsPresenter, 0);
            Grid.SetColumnSpan(ActionsPresenter, 2);
            ActionsPresenter.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            Grid.SetRow(ActionsPresenter, 0);
            Grid.SetColumn(ActionsPresenter, 1);
            Grid.SetColumnSpan(ActionsPresenter, 1);
            ActionsPresenter.HorizontalAlignment = HorizontalAlignment.Right;
        }
    }

    private static void OnTitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageHeader header)
        {
            header.TitleBlock.Text = e.NewValue as string ?? string.Empty;
        }
    }

    private static void OnSubtitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageHeader header)
        {
            var text = e.NewValue as string ?? string.Empty;
            header.SubtitleBlock.Text = text;
            header.SubtitleBlock.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private static void OnActionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageHeader header)
        {
            header.ActionsPresenter.Content = e.NewValue;
        }
    }

    private static void OnShowTitleBlockChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageHeader header)
        {
            var show = (bool)e.NewValue;
            header.TitlePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            header.HeaderRoot.ColumnDefinitions[0].Width = show ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            if (!show)
            {
                Grid.SetRow(header.ActionsPresenter, 0);
                Grid.SetColumn(header.ActionsPresenter, 1);
                Grid.SetColumnSpan(header.ActionsPresenter, 1);
                header.ActionsPresenter.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else
            {
                header.ActionsPresenter.HorizontalAlignment = header._isStacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            }
        }
    }
}
