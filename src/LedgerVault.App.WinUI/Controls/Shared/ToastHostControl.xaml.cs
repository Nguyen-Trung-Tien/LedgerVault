using LedgerVault.App.WinUI.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace LedgerVault.App.WinUI.Controls.Shared;

/// <summary>
/// Floating Obsidian Vault toast host anchored at bottom-right (stretches cleanly on UltraCompact).
/// Features semantic accent strip, tactile Fluent icon badge, countdown progress bar, hover-to-pause,
/// max 3 concurrent toasts, and smooth slide/fade transitions.
/// </summary>
public sealed partial class ToastHostControl : UserControl
{
    private const int MaxVisibleToasts = 3;
    private const int TickIntervalMs = 50;

    private readonly List<ToastEntry> _entries = [];
    private ToastNotificationService? _service;
    private bool _isCompactWidth;

    public ToastHostControl()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyResponsiveLayout();
    }

    public void AttachService(ToastNotificationService service)
    {
        if (_service is not null)
        {
            _service.ToastRequested -= OnToastRequested;
        }

        _service = service;
        _service.ToastRequested += OnToastRequested;
    }

    public void UpdateViewportWidth(double viewportWidth)
    {
        var compact = viewportWidth < 680;
        if (compact == _isCompactWidth)
        {
            return;
        }

        _isCompactWidth = compact;
        ApplyResponsiveLayout();
    }

    private void ApplyResponsiveLayout()
    {
        if (_isCompactWidth)
        {
            HorizontalAlignment = HorizontalAlignment.Stretch;
            Margin = new Thickness(12, 0, 12, 14);
            ToastStack.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        else
        {
            HorizontalAlignment = HorizontalAlignment.Right;
            Margin = new Thickness(16, 0, 20, 20);
            ToastStack.HorizontalAlignment = HorizontalAlignment.Right;
        }

        foreach (var entry in _entries)
        {
            entry.Root.MinWidth = _isCompactWidth ? 0 : 300;
            entry.Root.MaxWidth = _isCompactWidth ? double.PositiveInfinity : 400;
            entry.Root.HorizontalAlignment = _isCompactWidth ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        }
    }

    private void OnToastRequested(object? sender, ToastNotification toast)
    {
        DispatcherQueue.TryEnqueue(() => EnqueueToast(toast));
    }

    private void EnqueueToast(ToastNotification toast)
    {
        while (_entries.Count >= MaxVisibleToasts)
        {
            DismissEntry(_entries[0]);
        }

        var entry = BuildToastCard(toast);
        _entries.Add(entry);
        ToastStack.Children.Add(entry.Root);

        PlayEnterAnimation(entry.Root);
        entry.Timer.Start();
    }

    private ToastEntry BuildToastCard(ToastNotification toast)
    {
        var theme = ActualTheme;
        var (accentKey, badgeBgKey, glyph) = toast.Severity switch
        {
            ToastSeverity.Success => ("Brush.Status.Income", "Brush.Badge.IncomeBg", "\uE73E"),
            ToastSeverity.Warning => ("Brush.Status.Warning", "Brush.Badge.WarningBg", "\uE7BA"),
            ToastSeverity.Error => ("Brush.Status.Expense", "Brush.Badge.ExpenseBg", "\uEA39"),
            _ => ("Brush.Accent.Brand", "Brush.Badge.TransferBg", "\uE946")
        };

        var accentBrush = ThemeService.ResolveBrush(accentKey, theme);
        var badgeBgBrush = ThemeService.ResolveBrush(badgeBgKey, theme);
        var surfaceBrush = ThemeService.ResolveBrush("Brush.Surface.L2", theme);
        var borderBrush = ThemeService.ResolveBrush("Brush.Border.Hairline", theme);
        var titleBrush = ThemeService.ResolveBrush("Brush.Text.Primary", theme);
        var msgBrush = ThemeService.ResolveBrush("Brush.Text.Secondary", theme);

        var cardBorder = new Border
        {
            Background = surfaceBrush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            MinWidth = _isCompactWidth ? 0 : 300,
            MaxWidth = _isCompactWidth ? double.PositiveInfinity : 400,
            HorizontalAlignment = _isCompactWidth ? HorizontalAlignment.Stretch : HorizontalAlignment.Right,
            RenderTransform = new TranslateTransform { Y = 18 },
            Opacity = 0,
            Shadow = new ThemeShadow(),
            Translation = new System.Numerics.Vector3(0, 0, 24)
        };

        var outerGrid = new Grid();
        outerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3) });

        var contentGrid = new Grid
        {
            ColumnSpacing = 10
        };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Left semantic accent strip
        var accentStrip = new Border
        {
            Background = accentBrush,
            CornerRadius = new CornerRadius(10, 0, 0, 0),
            Margin = new Thickness(0)
        };
        Grid.SetColumn(accentStrip, 0);
        contentGrid.Children.Add(accentStrip);

        // Tactile Fluent icon badge
        var iconBadge = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(6),
            Background = badgeBgBrush,
            VerticalAlignment = VerticalAlignment.Center,
            UseLayoutRounding = true,
            Margin = new Thickness(0, 12, 0, 12)
        };
        iconBadge.Child = new FontIcon
        {
            Glyph = glyph,
            FontSize = 14,
            Foreground = accentBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(iconBadge, 1);
        contentGrid.Children.Add(iconBadge);

        // Title + message + optional action button
        var textStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 10)
        };
        textStack.Children.Add(new TextBlock
        {
            Text = toast.Title,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = titleBrush,
            TextWrapping = TextWrapping.Wrap
        });

        if (!string.IsNullOrWhiteSpace(toast.Message))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = toast.Message,
                FontSize = 12,
                Foreground = msgBrush,
                TextWrapping = TextWrapping.Wrap
            });
        }

        if (!string.IsNullOrWhiteSpace(toast.ActionLabel) && toast.OnAction is not null)
        {
            var actionBtn = new HyperlinkButton
            {
                Content = toast.ActionLabel,
                Padding = new Thickness(0, 4, 0, 0),
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            };
            actionBtn.Click += (_, _) =>
            {
                toast.OnAction.Invoke();
                var match = _entries.FirstOrDefault(e => e.Toast.Id == toast.Id);
                if (match is not null) DismissEntry(match);
            };
            textStack.Children.Add(actionBtn);
        }

        Grid.SetColumn(textStack, 2);
        contentGrid.Children.Add(textStack);

        // Subtle close button
        var closeBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE711", FontSize = 10, Foreground = msgBrush },
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Width = 26,
            Height = 26,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 8, 0),
            CornerRadius = new CornerRadius(6)
        };
        Grid.SetColumn(closeBtn, 3);
        contentGrid.Children.Add(closeBtn);

        Grid.SetRow(contentGrid, 0);
        outerGrid.Children.Add(contentGrid);

        // Bottom countdown progress track
        var progressTrack = new Border
        {
            Height = 3,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(0, 0, 10, 10),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
        };
        var progressFill = new Border
        {
            Height = 3,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = accentBrush,
            CornerRadius = new CornerRadius(0, 0, 0, 10),
            Opacity = 0.75
        };
        progressTrack.Child = progressFill;
        Grid.SetRow(progressTrack, 1);
        outerGrid.Children.Add(progressTrack);

        cardBorder.Child = outerGrid;

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(TickIntervalMs);

        var entry = new ToastEntry(toast, cardBorder, progressFill, progressTrack, timer);

        closeBtn.Click += (_, _) => DismissEntry(entry);
        cardBorder.PointerEntered += (_, _) => entry.IsPaused = true;
        cardBorder.PointerExited += (_, _) => entry.IsPaused = false;

        timer.Tick += (_, _) =>
        {
            if (entry.IsDismissing || entry.IsPaused)
            {
                return;
            }

            entry.ElapsedMs += TickIntervalMs;
            var remainingRatio = Math.Clamp(1.0 - (double)entry.ElapsedMs / toast.DurationMs, 0.0, 1.0);
            if (progressTrack.ActualWidth > 0)
            {
                progressFill.Width = progressTrack.ActualWidth * remainingRatio;
            }

            if (entry.ElapsedMs >= toast.DurationMs)
            {
                DismissEntry(entry);
            }
        };

        return entry;
    }

    private void DismissEntry(ToastEntry entry)
    {
        if (entry.IsDismissing)
        {
            return;
        }

        entry.IsDismissing = true;
        entry.Timer.Stop();
        _entries.Remove(entry);

        var sb = new Storyboard();
        var fadeOut = new DoubleAnimation
        {
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(fadeOut, entry.Root);
        Storyboard.SetTargetProperty(fadeOut, "Opacity");

        var slideDown = new DoubleAnimation
        {
            To = 12,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        Storyboard.SetTarget(slideDown, entry.Root.RenderTransform);
        Storyboard.SetTargetProperty(slideDown, "Y");

        sb.Children.Add(fadeOut);
        sb.Children.Add(slideDown);
        sb.Completed += (_, _) => ToastStack.Children.Remove(entry.Root);
        sb.Begin();
    }

    private static void PlayEnterAnimation(Border card)
    {
        var sb = new Storyboard();
        var fadeIn = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(220)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fadeIn, card);
        Storyboard.SetTargetProperty(fadeIn, "Opacity");

        var slideUp = new DoubleAnimation
        {
            From = 18,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(240)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(slideUp, card.RenderTransform);
        Storyboard.SetTargetProperty(slideUp, "Y");

        sb.Children.Add(fadeIn);
        sb.Children.Add(slideUp);
        sb.Begin();
    }

    private sealed class ToastEntry(
        ToastNotification toast,
        Border root,
        Border progressFill,
        Border progressTrack,
        DispatcherQueueTimer timer)
    {
        public ToastNotification Toast { get; } = toast;
        public Border Root { get; } = root;
        public Border ProgressFill { get; } = progressFill;
        public Border ProgressTrack { get; } = progressTrack;
        public DispatcherQueueTimer Timer { get; } = timer;
        public int ElapsedMs { get; set; }
        public bool IsPaused { get; set; }
        public bool IsDismissing { get; set; }
    }
}
