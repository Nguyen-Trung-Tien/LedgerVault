using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace LedgerVault.App.WinUI.Controls.Shared;

[ContentProperty(Name = nameof(PopulatedContent))]
public sealed partial class PageStatePresenter : UserControl
{
    public static readonly DependencyProperty IsLoadingProperty = DependencyProperty.Register(
        nameof(IsLoading), typeof(bool), typeof(PageStatePresenter), new PropertyMetadata(false, OnStateChanged));

    public static readonly DependencyProperty IsEmptyProperty = DependencyProperty.Register(
        nameof(IsEmpty), typeof(bool), typeof(PageStatePresenter), new PropertyMetadata(false, OnStateChanged));

    public static readonly DependencyProperty HasErrorProperty = DependencyProperty.Register(
        nameof(HasError), typeof(bool), typeof(PageStatePresenter), new PropertyMetadata(false, OnStateChanged));

    public static readonly DependencyProperty HasPartialNoticeProperty = DependencyProperty.Register(
        nameof(HasPartialNotice), typeof(bool), typeof(PageStatePresenter), new PropertyMetadata(false, OnPartialChanged));

    public static readonly DependencyProperty PartialNoticeTextProperty = DependencyProperty.Register(
        nameof(PartialNoticeText), typeof(string), typeof(PageStatePresenter), new PropertyMetadata(string.Empty, OnPartialChanged));

    public static readonly DependencyProperty ErrorCodeProperty = DependencyProperty.Register(
        nameof(ErrorCode), typeof(string), typeof(PageStatePresenter), new PropertyMetadata(string.Empty, OnErrorChanged));

    public static readonly DependencyProperty ErrorMessageProperty = DependencyProperty.Register(
        nameof(ErrorMessage), typeof(string), typeof(PageStatePresenter), new PropertyMetadata(string.Empty, OnErrorChanged));

    public static readonly DependencyProperty EmptyGlyphProperty = DependencyProperty.Register(
        nameof(EmptyGlyph), typeof(string), typeof(PageStatePresenter), new PropertyMetadata("\uE8F1", OnEmptyChanged));

    public static readonly DependencyProperty EmptyTitleProperty = DependencyProperty.Register(
        nameof(EmptyTitle), typeof(string), typeof(PageStatePresenter), new PropertyMetadata(string.Empty, OnEmptyChanged));

    public static readonly DependencyProperty EmptyDescriptionProperty = DependencyProperty.Register(
        nameof(EmptyDescription), typeof(string), typeof(PageStatePresenter), new PropertyMetadata(string.Empty, OnEmptyChanged));

    public static readonly DependencyProperty EmptyActionTextProperty = DependencyProperty.Register(
        nameof(EmptyActionText), typeof(string), typeof(PageStatePresenter), new PropertyMetadata(string.Empty, OnEmptyChanged));

    public static readonly DependencyProperty PopulatedContentProperty = DependencyProperty.Register(
        nameof(PopulatedContent), typeof(object), typeof(PageStatePresenter), new PropertyMetadata(null, OnPopulatedChanged));

    public event RoutedEventHandler? EmptyActionClick;
    public event RoutedEventHandler? RetryClick;

    public PageStatePresenter()
    {
        InitializeComponent();
        UpdateVisualStates();
    }

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public bool IsEmpty
    {
        get => (bool)GetValue(IsEmptyProperty);
        set => SetValue(IsEmptyProperty, value);
    }

    public bool HasError
    {
        get => (bool)GetValue(HasErrorProperty);
        set => SetValue(HasErrorProperty, value);
    }

    public bool HasPartialNotice
    {
        get => (bool)GetValue(HasPartialNoticeProperty);
        set => SetValue(HasPartialNoticeProperty, value);
    }

    public string PartialNoticeText
    {
        get => (string)GetValue(PartialNoticeTextProperty);
        set => SetValue(PartialNoticeTextProperty, value);
    }

    public string ErrorCode
    {
        get => (string)GetValue(ErrorCodeProperty);
        set => SetValue(ErrorCodeProperty, value);
    }

    public string ErrorMessage
    {
        get => (string)GetValue(ErrorMessageProperty);
        set => SetValue(ErrorMessageProperty, value);
    }

    public string EmptyGlyph
    {
        get => (string)GetValue(EmptyGlyphProperty);
        set => SetValue(EmptyGlyphProperty, value);
    }

    public string EmptyTitle
    {
        get => (string)GetValue(EmptyTitleProperty);
        set => SetValue(EmptyTitleProperty, value);
    }

    public string EmptyDescription
    {
        get => (string)GetValue(EmptyDescriptionProperty);
        set => SetValue(EmptyDescriptionProperty, value);
    }

    public string EmptyActionText
    {
        get => (string)GetValue(EmptyActionTextProperty);
        set => SetValue(EmptyActionTextProperty, value);
    }

    public object? PopulatedContent
    {
        get => GetValue(PopulatedContentProperty);
        set => SetValue(PopulatedContentProperty, value);
    }

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageStatePresenter presenter)
        {
            presenter.UpdateVisualStates();
        }
    }

    private static void OnPartialChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageStatePresenter presenter)
        {
            presenter.PartialInfoBar.IsOpen = presenter.HasPartialNotice && !string.IsNullOrWhiteSpace(presenter.PartialNoticeText);
            presenter.PartialInfoBar.Message = presenter.PartialNoticeText;
        }
    }

    private static void OnErrorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageStatePresenter presenter)
        {
            presenter.ErrorView.SetRawError(presenter.ErrorCode, presenter.ErrorMessage);
        }
    }

    private static void OnEmptyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageStatePresenter presenter)
        {
            presenter.EmptyView.Glyph = presenter.EmptyGlyph;
            presenter.EmptyView.Title = presenter.EmptyTitle;
            presenter.EmptyView.Description = presenter.EmptyDescription;
            presenter.EmptyView.ActionText = presenter.EmptyActionText;
        }
    }

    private static void OnPopulatedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageStatePresenter presenter)
        {
            presenter.PopulatedPresenter.Content = e.NewValue;
        }
    }

    private void UpdateVisualStates()
    {
        LoadingView.Visibility = IsLoading ? Visibility.Visible : Visibility.Collapsed;
        ErrorView.Visibility = !IsLoading && HasError ? Visibility.Visible : Visibility.Collapsed;
        EmptyView.Visibility = !IsLoading && !HasError && IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        PopulatedPresenter.Visibility = !IsLoading && !HasError && !IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEmptyActionClick(object sender, RoutedEventArgs e) => EmptyActionClick?.Invoke(this, e);
    private void OnRetryClick(object sender, RoutedEventArgs e) => RetryClick?.Invoke(this, e);
}
