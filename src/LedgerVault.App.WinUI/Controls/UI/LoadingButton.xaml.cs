using System.Numerics;
using System.Windows.Input;
using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace LedgerVault.App.WinUI.Controls.UI;

/// <summary>
/// Anti-layout-shift Button that locks dimensions, replaces content with a 14x14 ProgressRing,
/// blocks double-clicks while IsLoading is true, and adds subtle 120ms tactile press feedback
/// respecting OS Reduce Motion settings.
/// </summary>
public sealed partial class LoadingButton : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(LoadingButton), new PropertyMetadata(string.Empty, OnTextChanged));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(LoadingButton), new PropertyMetadata(string.Empty, OnGlyphChanged));

    public static readonly DependencyProperty IsLoadingProperty = DependencyProperty.Register(
        nameof(IsLoading), typeof(bool), typeof(LoadingButton), new PropertyMetadata(false, OnIsLoadingChanged));

    public static readonly DependencyProperty VariantProperty = DependencyProperty.Register(
        nameof(Variant), typeof(string), typeof(LoadingButton), new PropertyMetadata("Default", OnVariantChanged));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(LoadingButton), new PropertyMetadata(null));

    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(
        nameof(CommandParameter), typeof(object), typeof(LoadingButton), new PropertyMetadata(null));

    private readonly MotionPreferences? _motion;

    public event RoutedEventHandler? Click;

    public LoadingButton()
    {
        InitializeComponent();
        _motion = App.Services?.GetService<MotionPreferences>();
        InnerButton.ScaleTransition = new Vector3Transition
        {
            Duration = _motion?.PressFeedbackDuration ?? TimeSpan.FromMilliseconds(120)
        };
        InnerButton.AddHandler(PointerPressedEvent, new PointerEventHandler(OnPointerPressedTactile), handledEventsToo: true);
        InnerButton.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnPointerReleasedTactile), handledEventsToo: true);
        InnerButton.AddHandler(PointerExitedEvent, new PointerEventHandler(OnPointerReleasedTactile), handledEventsToo: true);
        InnerButton.AddHandler(PointerCanceledEvent, new PointerEventHandler(OnPointerReleasedTactile), handledEventsToo: true);
        InnerButton.SizeChanged += (_, e) => InnerButton.CenterPoint = new Vector3((float)(e.NewSize.Width / 2.0), (float)(e.NewSize.Height / 2.0), 0f);
        ApplyVariant("Default");
    }

    private void OnPointerPressedTactile(object sender, PointerRoutedEventArgs e)
    {
        if (IsLoading || (_motion?.IsReducedMotion ?? false))
        {
            return;
        }
        InnerButton.Scale = new Vector3(0.985f, 0.985f, 1f);
    }

    private void OnPointerReleasedTactile(object sender, PointerRoutedEventArgs e)
    {
        InnerButton.Scale = Vector3.One;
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

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public string Variant
    {
        get => (string)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LoadingButton btn)
        {
            btn.LabelBlock.Text = e.NewValue as string ?? string.Empty;
        }
    }

    private static void OnGlyphChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LoadingButton btn)
        {
            var glyph = e.NewValue as string ?? string.Empty;
            btn.IconGlyph.Glyph = glyph;
            btn.IconGlyph.Visibility = string.IsNullOrEmpty(glyph) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private static void OnIsLoadingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LoadingButton btn && e.NewValue is bool loading)
        {
            // Hide content via Opacity so the button preserves its exact measured Width/Height.
            btn.ContentPanel.Opacity = loading ? 0 : 1;
            btn.Spinner.IsActive = loading;
            btn.Spinner.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            btn.InnerButton.IsEnabled = !loading;
        }
    }

    private static void OnVariantChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LoadingButton btn)
        {
            btn.ApplyVariant(e.NewValue as string ?? "Default");
        }
    }

    private void ApplyVariant(string variant)
    {
        var styleKey = variant switch
        {
            "Primary" => "LedgerPrimaryButtonStyle",
            "Danger" => "LedgerDangerButtonStyle",
            _ => "LedgerButtonStyle"
        };

        if (global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(styleKey, out var res) && res is Style style)
        {
            InnerButton.Style = style;
        }
    }

    private void OnInnerClick(object sender, RoutedEventArgs e)
    {
        if (IsLoading)
        {
            return;
        }

        Click?.Invoke(this, e);
        if (Command is not null && Command.CanExecute(CommandParameter))
        {
            Command.Execute(CommandParameter);
        }
    }
}
