using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using Windows.UI.Core;

namespace LedgerVault.App.WinUI.Controls.UI;

/// <summary>
/// Seamless unified-shell Obsidian Vault password input with leading lock/key icon,
/// integrated ghost reveal toggle, Caps Lock warning pill, optional 4-segment strength meter,
/// match indicator, and GPU-composited error shake.
/// </summary>
public sealed partial class VaultPasswordBox : UserControl
{
    private readonly Border[] _segments;
    private readonly LocalizationService? _loc;
    private readonly MotionPreferences? _motion;

    private Storyboard? _shakeStoryboard;
    private bool _isFocused;
    private bool _isHovered;
    private bool _hasError;
    private bool? _matchState;
    private bool _showStrengthMeter;
    private int _minLength;

    public event EventHandler<string>? PasswordChanged;
    public event EventHandler? EnterPressed;

    public VaultPasswordBox()
    {
        _loc = App.Services.GetService<LocalizationService>();
        _motion = App.Services.GetService<MotionPreferences>();
        InitializeComponent();

        _segments = [Seg0, Seg1, Seg2, Seg3];

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ActualThemeChanged += OnActualThemeChanged;
        IsEnabledChanged += OnIsEnabledChanged;

        UpdateLocalizedChrome();
        UpdateShellVisualState();
    }

    public string Header
    {
        get => HeaderText.Text;
        set
        {
            HeaderText.Text = value ?? string.Empty;
            AutomationProperties.SetName(InnerPasswordBox, string.IsNullOrWhiteSpace(value) ? "Password" : value);
            UpdateHeaderRowVisibility();
        }
    }

    public string PlaceholderText
    {
        get => InnerPasswordBox.PlaceholderText;
        set => InnerPasswordBox.PlaceholderText = value ?? string.Empty;
    }

    public string LeadingGlyph
    {
        get => LeadingIcon.Glyph;
        set => LeadingIcon.Glyph = string.IsNullOrEmpty(value) ? "\uE8D7" : value;
    }

    public int MaxLength
    {
        get => InnerPasswordBox.MaxLength;
        set => InnerPasswordBox.MaxLength = value;
    }

    public int MinLength
    {
        get => _minLength;
        set
        {
            _minLength = Math.Max(0, value);
            UpdateStrengthMeter();
        }
    }

    public bool ShowStrengthMeter
    {
        get => _showStrengthMeter;
        set
        {
            _showStrengthMeter = value;
            UpdateStrengthMeter();
        }
    }

    public string Password
    {
        get => InnerPasswordBox.Password;
        set => InnerPasswordBox.Password = value ?? string.Empty;
    }

    public void FocusInput()
    {
        if (!IsEnabled) return;
        InnerPasswordBox.Focus(FocusState.Programmatic);
    }

    public void SetErrorState(bool hasError)
    {
        _hasError = hasError;
        UpdateShellVisualState();
    }

    /// <summary>
    /// Updates the inline match indicator on confirm-password fields (null = hidden, true = matched, false = mismatch).
    /// </summary>
    public void SetMatchState(bool? isMatch)
    {
        _matchState = isMatch;
        UpdateMatchStatusUi();
        UpdateShellVisualState();
    }

    public void TriggerErrorShake()
    {
        _hasError = true;
        UpdateShellVisualState();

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
        UpdateLocalizedChrome();
        UpdateShellVisualState();
        UpdateStrengthMeter();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_loc is not null)
        {
            _loc.LanguageChanged -= OnLanguageChanged;
        }
        _shakeStoryboard?.Stop();
    }

    private void OnLanguageChanged(object? sender, string lang)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateLocalizedChrome();
            UpdateStrengthMeter();
            UpdateMatchStatusUi();
        });
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        UpdateShellVisualState();
        UpdateStrengthMeter();
        UpdateMatchStatusUi();
    }

    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        InnerPasswordBox.IsEnabled = IsEnabled;
        RevealButton.IsEnabled = IsEnabled;
        ShellBorder.Opacity = IsEnabled ? 1.0 : 0.48;
        if (!IsEnabled)
        {
            _isFocused = false;
            CapsLockBadge.Visibility = Visibility.Collapsed;
        }
        UpdateShellVisualState();
    }

    private void UpdateHeaderRowVisibility()
    {
        var hasHeader = !string.IsNullOrWhiteSpace(HeaderText.Text);
        var hasMatch = _matchState.HasValue;
        HeaderRow.Visibility = (hasHeader || hasMatch) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateLocalizedChrome()
    {
        var isRevealed = InnerPasswordBox.PasswordRevealMode == PasswordRevealMode.Visible;
        var tip = isRevealed
            ? (_loc?.GetString("Common.HidePassword", "Ẩn mật khẩu") ?? "Ẩn mật khẩu")
            : (_loc?.GetString("Common.ShowPassword", "Hiện mật khẩu") ?? "Hiện mật khẩu");

        RevealIcon.Glyph = isRevealed ? "\uED1A" : "\uE7B3";
        ToolTipService.SetToolTip(RevealButton, tip);
        AutomationProperties.SetName(RevealButton, tip);

        CapsLockLabel.Text = _loc?.GetString("Common.CapsLockOn", "CAPS") ?? "CAPS";
        var capsTip = _loc?.GetString("Common.CapsLockTooltip", "Phím Caps Lock đang bật") ?? "Phím Caps Lock đang bật";
        ToolTipService.SetToolTip(CapsLockBadge, capsTip);
    }

    private void UpdateCapsLockIndicator()
    {
        if (!_isFocused || !IsEnabled)
        {
            CapsLockBadge.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            var capsState = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.CapitalLock);
            var isLocked = (capsState & CoreVirtualKeyStates.Locked) == CoreVirtualKeyStates.Locked;
            CapsLockBadge.Visibility = isLocked ? Visibility.Visible : Visibility.Collapsed;
        }
        catch
        {
            CapsLockBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateMatchStatusUi()
    {
        if (!_matchState.HasValue)
        {
            MatchStatusPanel.Visibility = Visibility.Collapsed;
            UpdateHeaderRowVisibility();
            return;
        }

        MatchStatusPanel.Visibility = Visibility.Visible;
        if (_matchState.Value)
        {
            MatchStatusIcon.Glyph = "\uE73E";
            MatchStatusText.Text = _loc?.GetString("Password.MatchOk", "Khớp") ?? "Khớp";
            if (ThemeService.ResolveBrush("Brush.Accent.Emerald", this) is { } emerald)
            {
                MatchStatusIcon.Foreground = emerald;
                MatchStatusText.Foreground = emerald;
            }
        }
        else
        {
            MatchStatusIcon.Glyph = "\uE711";
            MatchStatusText.Text = _loc?.GetString("Password.MatchMismatch", "Chưa khớp") ?? "Chưa khớp";
            if (ThemeService.ResolveBrush("Brush.Status.Expense", this) is { } err)
            {
                MatchStatusIcon.Foreground = err;
                MatchStatusText.Foreground = err;
            }
        }

        UpdateHeaderRowVisibility();
    }

    private void UpdateShellVisualState()
    {
        var borderHairline = ThemeService.ResolveBrush("Brush.Border.Hairline", this);
        var borderStrong = ThemeService.ResolveBrush("Brush.Border.Strong", this);
        var borderFocus = ThemeService.ResolveBrush("Brush.Focus.Ring", this);
        var borderError = ThemeService.ResolveBrush("Brush.Status.Expense", this);
        var borderSuccess = ThemeService.ResolveBrush("Brush.Accent.Emerald", this);
        var surfaceNormal = ThemeService.ResolveBrush("Brush.Surface.L2", this);
        var surfaceFocused = ThemeService.ResolveBrush("Brush.Surface.L3", this);
        var iconNormal = ThemeService.ResolveBrush("Brush.Text.Secondary", this);
        var iconActive = ThemeService.ResolveBrush("Brush.Accent.Signature", this);

        ShellBorder.Background = _isFocused ? surfaceFocused : surfaceNormal;

        if (_hasError || _matchState == false)
        {
            ShellBorder.BorderBrush = borderError;
            LeadingIcon.Foreground = borderError;
        }
        else if (_isFocused)
        {
            ShellBorder.BorderBrush = borderFocus;
            LeadingIcon.Foreground = iconActive;
        }
        else if (_matchState == true)
        {
            ShellBorder.BorderBrush = borderSuccess;
            LeadingIcon.Foreground = borderSuccess;
        }
        else if (_isHovered)
        {
            ShellBorder.BorderBrush = borderStrong;
            LeadingIcon.Foreground = iconNormal;
        }
        else
        {
            ShellBorder.BorderBrush = borderHairline;
            LeadingIcon.Foreground = iconNormal;
        }
    }

    private void UpdateStrengthMeter()
    {
        var pw = InnerPasswordBox.Password ?? string.Empty;
        if (!_showStrengthMeter || pw.Length == 0)
        {
            StrengthPanel.Visibility = Visibility.Collapsed;
            return;
        }

        StrengthPanel.Visibility = Visibility.Visible;
        var level = EvaluateStrength(pw, _minLength);

        var inactiveBrush = ThemeService.ResolveBrush("Brush.Skeleton.Base", this);
        var activeKey = level switch
        {
            1 => "Brush.Status.Expense",
            2 => "Brush.Status.Warning",
            3 => "Brush.Accent.Signature",
            _ => "Brush.Accent.Emerald"
        };
        var activeBrush = ThemeService.ResolveBrush(activeKey, this);

        for (var i = 0; i < _segments.Length; i++)
        {
            _segments[i].Background = i < level ? activeBrush : inactiveBrush;
        }

        StrengthLabelText.Text = level switch
        {
            1 => _loc?.GetString("Password.Strength.Weak", "Yếu") ?? "Yếu",
            2 => _loc?.GetString("Password.Strength.Fair", "Trung bình") ?? "Trung bình",
            3 => _loc?.GetString("Password.Strength.Good", "Khá") ?? "Khá",
            _ => _loc?.GetString("Password.Strength.Strong", "Mạnh") ?? "Mạnh"
        };
        StrengthLabelText.Foreground = activeBrush;

        LengthCountText.Text = _minLength > 0
            ? $"{pw.Length}/{_minLength}+"
            : pw.Length.ToString();
    }

    private static int EvaluateStrength(string password, int minLength)
    {
        var targetMin = minLength > 0 ? minLength : 8;
        if (password.Length < targetMin)
        {
            return 1;
        }

        var score = 1;
        var hasLower = false;
        var hasUpper = false;
        var hasDigit = false;
        var hasSymbol = false;

        foreach (var ch in password)
        {
            if (char.IsLower(ch)) hasLower = true;
            else if (char.IsUpper(ch)) hasUpper = true;
            else if (char.IsDigit(ch)) hasDigit = true;
            else hasSymbol = true;
        }

        var categories = (hasLower ? 1 : 0) + (hasUpper ? 1 : 0) + (hasDigit ? 1 : 0) + (hasSymbol ? 1 : 0);
        if (categories >= 2) score++;
        if (categories >= 3 && password.Length >= targetMin + 2) score++;
        if (categories >= 4 || (categories >= 3 && password.Length >= targetMin + 6)) score++;

        return Math.Clamp(score, 1, 4);
    }

    private void OnToggleRevealClick(object sender, RoutedEventArgs e)
    {
        var reveal = InnerPasswordBox.PasswordRevealMode != PasswordRevealMode.Visible;
        InnerPasswordBox.PasswordRevealMode = reveal ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden;
        UpdateLocalizedChrome();
        FocusInput();
    }

    private void OnShellPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isHovered = true;
        UpdateShellVisualState();
    }

    private void OnShellPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isHovered = false;
        UpdateShellVisualState();
    }

    private void OnShellPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        FocusInput();
    }

    private void OnInnerGotFocus(object sender, RoutedEventArgs e)
    {
        _isFocused = true;
        UpdateShellVisualState();
        UpdateCapsLockIndicator();
    }

    private void OnInnerLostFocus(object sender, RoutedEventArgs e)
    {
        _isFocused = false;
        CapsLockBadge.Visibility = Visibility.Collapsed;
        UpdateShellVisualState();
    }

    private void OnInnerKeyDown(object sender, KeyRoutedEventArgs e)
    {
        UpdateCapsLockIndicator();
        if (e.Key == VirtualKey.Enter && EnterPressed is not null)
        {
            e.Handled = true;
            EnterPressed.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnInnerKeyUp(object sender, KeyRoutedEventArgs e)
    {
        UpdateCapsLockIndicator();
    }

    private void OnInnerPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_hasError)
        {
            _hasError = false;
            UpdateShellVisualState();
        }
        UpdateStrengthMeter();
        PasswordChanged?.Invoke(this, InnerPasswordBox.Password);
    }
}
