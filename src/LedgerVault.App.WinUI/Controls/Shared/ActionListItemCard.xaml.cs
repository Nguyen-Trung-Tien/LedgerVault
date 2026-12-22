using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace LedgerVault.App.WinUI.Controls.Shared;

/// <summary>
/// Responsive card row that places TrailingContent beside MainContent on wide windows
/// and wraps TrailingContent neatly below on narrow windows (&lt; WrapWidth).
/// </summary>
[ContentProperty(Name = nameof(MainContent))]
public sealed partial class ActionListItemCard : UserControl
{
    private bool _isWrapped;

    public static readonly DependencyProperty MainContentProperty = DependencyProperty.Register(
        nameof(MainContent), typeof(object), typeof(ActionListItemCard), new PropertyMetadata(null, OnContentChanged));

    public static readonly DependencyProperty TrailingContentProperty = DependencyProperty.Register(
        nameof(TrailingContent), typeof(object), typeof(ActionListItemCard), new PropertyMetadata(null, OnContentChanged));

    public static readonly DependencyProperty WrapWidthProperty = DependencyProperty.Register(
        nameof(WrapWidth), typeof(double), typeof(ActionListItemCard), new PropertyMetadata(520.0));

    public ActionListItemCard()
    {
        InitializeComponent();
    }

    public object? MainContent
    {
        get => GetValue(MainContentProperty);
        set => SetValue(MainContentProperty, value);
    }

    public object? TrailingContent
    {
        get => GetValue(TrailingContentProperty);
        set => SetValue(TrailingContentProperty, value);
    }

    public double WrapWidth
    {
        get => (double)GetValue(WrapWidthProperty);
        set => SetValue(WrapWidthProperty, value);
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ActionListItemCard card)
        {
            card.MainPresenter.Content = card.MainContent;
            card.TrailingPresenter.Content = card.TrailingContent;
        }
    }

    private void OnCardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var shouldWrap = e.NewSize.Width > 0 && e.NewSize.Width < WrapWidth;
        if (shouldWrap == _isWrapped)
        {
            return;
        }

        _isWrapped = shouldWrap;
        if (shouldWrap)
        {
            Grid.SetRow(TrailingPresenter, 1);
            Grid.SetColumn(TrailingPresenter, 0);
            Grid.SetColumnSpan(TrailingPresenter, 2);
            TrailingPresenter.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            Grid.SetRow(TrailingPresenter, 0);
            Grid.SetColumn(TrailingPresenter, 1);
            Grid.SetColumnSpan(TrailingPresenter, 1);
            TrailingPresenter.HorizontalAlignment = HorizontalAlignment.Right;
        }
    }
}
