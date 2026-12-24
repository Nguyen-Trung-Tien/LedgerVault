using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace LedgerVault.App.WinUI.Controls.UI;

/// <summary>
/// Precision 6-slot segmented Vault PIN input with Burnished Brass dots,
/// active slot caret/highlight, inline reveal toggle, digit-only filtering,
/// seamless paste/backspace, and GPU-composited error shake.
/// </summary>
public sealed partial class PinCodeInput : UserControl
{
    private const int PinLength = 6;

    private readonly Border[] _cells;
    private readonly Ellipse[] _dots;
    private readonly TextBlock[] _digits;
    private readonly Border[] _carets;
    private readonly Border[] _ticks;
    private readonly LocalizationService? _loc;
    private readonly MotionPreferences? _motion;

    private Storyboard? _caretStoryboard;
    private Storyboard? _shakeStoryboard;
    private bool _isFocused;
    private bool _isHovered;
    private bool _isRevealed;
    private bool _hasError;
    private bool _isCompact;
    private bool _showRevealToggle = true;
    private bool _suppressTextChanged;
    private string _pin = string.Empty;

    public event EventHandler<string>? PinChanged;
    public event EventHandler<string>? PinCompleted;
    public event EventHandler? EnterPressed;

    public PinCodeInput()
    {
        _loc = App.Services.GetService<LocalizationService>();
        _motion = App.Services.GetService<MotionPreferences>();
        InitializeComponent();

        _cells = [Cell0, Cell1, Cell2, Cell3, Cell4, Cell5];
        _dots = [Dot0, Dot1, Dot2, Dot3, Dot4, Dot5];
        _digits = [Digit0, Digit1, Digit2, Digit3, Digit4, Digit5];
        _carets = [Caret0, Caret1, Caret2, Caret3, Caret4, Caret5];
        _ticks = [Tick0, Tick1, Tick2, Tick3, Tick4, Tick5];

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ActualThemeChanged += OnActualThemeChanged;
        IsEnabledChanged += OnIsEnabledChanged;

        UpdateRevealToggleUi();
        UpdateVisualSlots();
    }

    public string Header
    {
        get => HeaderText.Text;
        set
        {
            HeaderText.Text = value ?? string.Empty;
            HeaderText.Visibility = string.IsNullOrWhiteSpace(value) ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(HiddenInput, string.IsNullOrWhiteSpace(value) ? "6-digit PIN" : value);
            UpdateHeaderRowVisibility();
        }
    }

    public bool ShowRevealToggle
    {
        get => _showRevealToggle;
        set
        {
            _showRevealToggle = value;
            RevealButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            UpdateHeaderRowVisibility();
        }
    }

    public bool IsCompact
    {
        get => _isCompact;
        set
        {
            _isCompact = value;
            var height = value ? 40d : 48d;
            var fontSize = value ? 17d : 20d;
            var dotSize = value ? 8.5d : 10d;
            var caretHeight = value ? 16d : 20d;
            CellsGrid.ColumnSpacing = value ? 6d : 8d;

            for (var i = 0; i < PinLength; i++)
            {
                _cells[i].Height = height;
                _digits[i].FontSize = fontSize;
                _dots[i].Width = dotSize;
                _dots[i].Height = dotSize;
                _carets[i].Height = caretHeight;
            }
        }
    }

    public bool IsRevealed
    {
        get => _isRevealed;
        set
        {
            if (_isRevealed == value) return;
            _isRevealed = value;
            UpdateRevealToggleUi();
            UpdateVisualSlots();
        }
    }

    public string Pin
    {
        get => _pin;
        set
        {
            var sanitized = SanitizeDigits(value);
            if (string.Equals(_pin, sanitized, StringComparison.Ordinal)) return;
            _pin = sanitized;
            _suppressTextChanged = true;
            HiddenInput.Text = sanitized;
            HiddenInput.SelectionStart = sanitized.Length;
            _suppressTextChanged = false;
            UpdateVisualSlots();
            PinChanged?.Invoke(this, _pin);
        }
    }

    public void Clear()
    {
        _hasError = false;
        _pin = string.Empty;
        _suppressTextChanged = true;
        HiddenInput.Text = string.Empty;
        _suppressTextChanged = false;
        UpdateVisualSlots();
        PinChanged?.Invoke(this, string.Empty);
    }

    public void FocusInput()
    {
        if (!IsEnabled) return;
        HiddenInput.Focus(FocusState.Programmatic);
        HiddenInput.SelectionStart = HiddenInput.Text.Length;
    }

    public void SetErrorState(bool hasError)
    {
        _hasError = hasError;
        UpdateVisualSlots();
    }

    public void TriggerErrorShake()
    {
        _hasError = true;
        UpdateVisualSlots();

        if (_motion?.IsReducedMotion == true) return;

        _shakeStoryboard?.Stop();
        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(0), Value = 0 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(45), Value = -7 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(95), Value = 7 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(145), Value = -5 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(195), Value = 5 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(240), Value = -2 });
        anim.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(280), Value = 0 });

        Storyboard.SetTarget(anim, ShakeTransform);
        Storyboard.SetTargetProperty(anim, "X");

        _shakeStoryboard = new Storyboard();
        _shakeStoryboard.Children.Add(anim);
        _shakeStoryboard.Begin();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loc is not null)
        {
            _loc.LanguageChanged += OnLanguageChanged;
        }
        UpdateRevealToggleUi();
        UpdateVisualSlots();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_loc is not null)
        {
            _loc.LanguageChanged -= OnLanguageChanged;
        }
        StopCaretAnimation();
        _shakeStoryboard?.Stop();
    }

    private void OnLanguageChanged(object? sender, string lang)
    {
        DispatcherQueue.TryEnqueue(UpdateRevealToggleUi);
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        UpdateVisualSlots();
    }

    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        HiddenInput.IsEnabled = IsEnabled;
        RevealButton.IsEnabled = IsEnabled;
        CellsGrid.Opacity = IsEnabled ? 1.0 : 0.48;
        if (!IsEnabled)
        {
            _isFocused = false;
            StopCaretAnimation();
        }
        UpdateVisualSlots();
    }

    private void UpdateHeaderRowVisibility()
    {
        var hasHeader = HeaderText.Visibility == Visibility.Visible;
        HeaderRow.Visibility = (hasHeader || _showRevealToggle) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateRevealToggleUi()
    {
        var showText = _loc?.GetString("Common.ShowPin", "Hiện PIN") ?? "Hiện PIN";
        var hideText = _loc?.GetString("Common.HidePin", "Ẩn PIN") ?? "Ẩn PIN";
        var label = _isRevealed ? hideText : showText;

        RevealIcon.Glyph = _isRevealed ? "\uED1A" : "\uE7B3";
        RevealLabel.Text = label;
        ToolTipService.SetToolTip(RevealButton, label);
        AutomationProperties.SetName(RevealButton, label);
    }

    private void OnToggleRevealClick(object sender, RoutedEventArgs e)
    {
        _isRevealed = !_isRevealed;
        UpdateRevealToggleUi();
        UpdateVisualSlots();
        FocusInput();
    }

    private void OnSlotsPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        FocusInput();
    }

    private void OnSlotsPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isHovered = true;
        UpdateVisualSlots();
    }

    private void OnSlotsPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isHovered = false;
        UpdateVisualSlots();
    }

    private void OnHiddenGotFocus(object sender, RoutedEventArgs e)
    {
        _isFocused = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            HiddenInput.SelectionStart = HiddenInput.Text.Length;
            HiddenInput.SelectionLength = 0;
        });
        UpdateVisualSlots();
    }

    private void OnHiddenLostFocus(object sender, RoutedEventArgs e)
    {
        _isFocused = false;
        StopCaretAnimation();
        UpdateVisualSlots();
    }

    private void OnHiddenBeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args)
    {
        // Reject single non-digit keystrokes immediately with zero flicker;
        // allow multi-char paste to pass through to TextChanged for digit sanitization.
        if (args.NewText.Length == _pin.Length + 1 && args.NewText.Any(c => !char.IsAsciiDigit(c)))
        {
            args.Cancel = true;
        }
    }

    private void OnHiddenTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTextChanged) return;

        var raw = HiddenInput.Text ?? string.Empty;
        var sanitized = SanitizeDigits(raw);

        if (!string.Equals(raw, sanitized, StringComparison.Ordinal))
        {
            _suppressTextChanged = true;
            HiddenInput.Text = sanitized;
            HiddenInput.SelectionStart = sanitized.Length;
            _suppressTextChanged = false;
        }

        if (_hasError && sanitized.Length > 0)
        {
            _hasError = false;
        }

        var prevLength = _pin.Length;
        _pin = sanitized;
        UpdateVisualSlots();

        PinChanged?.Invoke(this, _pin);
        if (_pin.Length == PinLength && prevLength < PinLength)
        {
            PinCompleted?.Invoke(this, _pin);
        }
    }

    private void OnHiddenKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && EnterPressed is not null)
        {
            e.Handled = true;
            EnterPressed.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateVisualSlots()
    {
        var surfaceEmpty = ThemeService.ResolveBrush("Brush.Surface.L1", this);
        var surfaceFilled = ThemeService.ResolveBrush("Brush.Surface.L3", this);
        var surfaceActive = ThemeService.ResolveBrush("Brush.Surface.L2", this);
        var borderHairline = ThemeService.ResolveBrush("Brush.Border.Hairline", this);
        var borderStrong = ThemeService.ResolveBrush("Brush.Border.Strong", this);
        var borderActive = ThemeService.ResolveBrush("Brush.Accent.Signature", this);
        var borderComplete = ThemeService.ResolveBrush("Brush.Accent.Emerald", this);
        var borderError = ThemeService.ResolveBrush("Brush.Status.Expense", this);

        var len = _pin.Length;
        var isComplete = len == PinLength;
        var activeIndex = _isFocused && IsEnabled ? Math.Min(len, PinLength - 1) : -1;

        StopCaretAnimation();

        for (var i = 0; i < PinLength; i++)
        {
            var isFilled = i < len;
            var isActive = i == activeIndex;
            var isCaretSlot = _isFocused && IsEnabled && i == len && len < PinLength;

            // Cell content
            _dots[i].Visibility = isFilled && !_isRevealed ? Visibility.Visible : Visibility.Collapsed;
            _digits[i].Visibility = isFilled && _isRevealed ? Visibility.Visible : Visibility.Collapsed;
            if (isFilled)
            {
                _digits[i].Text = _pin[i].ToString();
            }

            _carets[i].Visibility = isCaretSlot ? Visibility.Visible : Visibility.Collapsed;
            _ticks[i].Visibility = isActive && !_hasError ? Visibility.Visible : Visibility.Collapsed;

            // Cell surface
            if (isFilled)
            {
                _cells[i].Background = surfaceFilled;
            }
            else if (isActive)
            {
                _cells[i].Background = surfaceActive;
            }
            else
            {
                _cells[i].Background = surfaceEmpty;
            }

            // Cell border
            if (_hasError)
            {
                _cells[i].BorderBrush = borderError;
            }
            else if (isActive)
            {
                _cells[i].BorderBrush = borderActive;
            }
            else if (isComplete)
            {
                _cells[i].BorderBrush = borderComplete;
            }
            else if (isFilled || _isHovered)
            {
                _cells[i].BorderBrush = borderStrong;
            }
            else
            {
                _cells[i].BorderBrush = borderHairline;
            }

            if (isCaretSlot)
            {
                StartCaretAnimation(_carets[i]);
            }
        }
    }

    private void StartCaretAnimation(Border caret)
    {
        if (_motion?.IsReducedMotion == true)
        {
            caret.Opacity = 1.0;
            return;
        }

        var anim = new DoubleAnimation
        {
            From = 1.0,
            To = 0.15,
            Duration = new Duration(TimeSpan.FromMilliseconds(520)),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        Storyboard.SetTarget(anim, caret);
        Storyboard.SetTargetProperty(anim, "Opacity");

        _caretStoryboard = new Storyboard();
        _caretStoryboard.Children.Add(anim);
        _caretStoryboard.Begin();
    }

    private void StopCaretAnimation()
    {
        if (_caretStoryboard is not null)
        {
            _caretStoryboard.Stop();
            _caretStoryboard = null;
        }
        for (var i = 0; i < PinLength; i++)
        {
            _carets[i].Opacity = 1.0;
        }
    }

    private static string SanitizeDigits(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        Span<char> buffer = stackalloc char[PinLength];
        var count = 0;
        foreach (var ch in input)
        {
            if (char.IsAsciiDigit(ch))
            {
                buffer[count++] = ch;
                if (count == PinLength) break;
            }
        }
        return new string(buffer[..count]);
    }
}
