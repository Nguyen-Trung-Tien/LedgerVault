using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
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

    private readonly MotionPreferences? _motion;
    private readonly List<ToastEntry> _entries = [];
    private ToastNotificationService? _service;
    private bool _isCompactWidth;

    public ToastHostControl()
    {
        InitializeComponent();
        _motion = App.Services?.GetService<MotionPreferences>();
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
        StartCountdown(entry);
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
            CornerRadius = new CornerRadius(8),
            MinWidth = _isCompactWidth ? 0 : 300,
            MaxWidth = _isCompactWidth ? double.PositiveInfinity : 400,
            HorizontalAlignment = _isCompactWidth ? HorizontalAlignment.Stretch : HorizontalAlignment.Right,
            Opacity = 0,
            Shadow = new ThemeShadow(),
            Translation = new System.Numerics.Vector3(0, 14, 24)
        };
        var panelDur = _motion?.PanelSlideDuration ?? TimeSpan.FromMilliseconds(200);
        var fadeDur = _motion?.StateSwapDuration ?? TimeSpan.FromMilliseconds(160);
        cardBorder.OpacityTransition = new ScalarTransition { Duration = fadeDur };
        cardBorder.TranslationTransition = new Vector3Transition { Duration = panelDur };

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
            CornerRadius = new CornerRadius(8, 0, 0, 0),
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
            CornerRadius = new CornerRadius(0, 0, 8, 8),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
        };
        var progressFill = new Border
        {
            Height = 3,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = accentBrush,
            CornerRadius = new CornerRadius(0, 0, 0, 8),
            Opacity = 0.75,
            RenderTransformOrigin = new Windows.Foundation.Point(0, 0.5),
            RenderTransform = new ScaleTransform { ScaleX = 1.0 }
        };
        progressTrack.Child = progressFill;
        Grid.SetRow(progressTrack, 1);
        outerGrid.Children.Add(progressTrack);

        cardBorder.Child = outerGrid;

        var timer = DispatcherQueue.CreateTimer();
        timer.IsRepeating = false;

        var entry = new ToastEntry(toast, cardBorder, progressFill, timer);

        closeBtn.Click += (_, _) => DismissEntry(entry);
        cardBorder.PointerEntered += (_, _) => PauseCountdown(entry);
        cardBorder.PointerExited += (_, _) => ResumeCountdown(entry);
        timer.Tick += (_, _) => DismissEntry(entry);

        return entry;
    }

    private void StartCountdown(ToastEntry entry)
    {
        entry.RemainingMs = Math.Max(100, entry.Toast.DurationMs);
        entry.StartedAtUtc = DateTimeOffset.UtcNow;
        entry.Timer.Interval = TimeSpan.FromMilliseconds(entry.RemainingMs);
        entry.Timer.Start();

        if (!(_motion?.IsReducedMotion ?? false) && entry.ProgressFill.RenderTransform is ScaleTransform st)
        {
            st.ScaleX = 1.0;
            var sb = new Storyboard();
            var shrink = new DoubleAnimation
            {
                From = 1.0,
                To = 0.0,
                Duration = new Duration(TimeSpan.FromMilliseconds(entry.RemainingMs))
            };
            Storyboard.SetTarget(shrink, st);
            Storyboard.SetTargetProperty(shrink, "ScaleX");
            sb.Children.Add(shrink);
            entry.ProgressStoryboard = sb;
            sb.Begin();
        }
    }

    private static void PauseCountdown(ToastEntry entry)
    {
        if (entry.IsDismissing || entry.IsPaused)
        {
            return;
        }

        entry.IsPaused = true;
        entry.Timer.Stop();
        var elapsed = (DateTimeOffset.UtcNow - entry.StartedAtUtc).TotalMilliseconds;
        entry.RemainingMs = Math.Max(0, entry.RemainingMs - elapsed);
        entry.ProgressStoryboard?.Pause();
    }

    private static void ResumeCountdown(ToastEntry entry)
    {
        if (entry.IsDismissing || !entry.IsPaused)
        {
            return;
        }

        entry.IsPaused = false;
        entry.StartedAtUtc = DateTimeOffset.UtcNow;
        entry.Timer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, entry.RemainingMs));
        entry.Timer.Start();
        entry.ProgressStoryboard?.Resume();
    }

    private void DismissEntry(ToastEntry entry)
    {
        if (entry.IsDismissing)
        {
            return;
        }

        entry.IsDismissing = true;
        entry.Timer.Stop();
        entry.ProgressStoryboard?.Stop();
        entry.ProgressStoryboard = null;
        _entries.Remove(entry);

        if (_motion?.IsReducedMotion ?? false)
        {
            ToastStack.Children.Remove(entry.Root);
            return;
        }

        entry.Root.Opacity = 0;
        entry.Root.Translation = new System.Numerics.Vector3(0, 12, 24);

        var cleanup = DispatcherQueue.CreateTimer();
        cleanup.IsRepeating = false;
        cleanup.Interval = _motion?.StateSwapDuration ?? TimeSpan.FromMilliseconds(180);
        cleanup.Tick += (_, _) =>
        {
            cleanup.Stop();
            ToastStack.Children.Remove(entry.Root);
        };
        cleanup.Start();
    }

    private void PlayEnterAnimation(Border card)
    {
        if (_motion?.IsReducedMotion ?? false)
        {
            card.Opacity = 1;
            card.Translation = new System.Numerics.Vector3(0, 0, 24);
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            card.Opacity = 1;
            card.Translation = new System.Numerics.Vector3(0, 0, 24);
        });
    }

    private sealed class ToastEntry(
        ToastNotification toast,
        Border root,
        Border progressFill,
        DispatcherQueueTimer timer)
    {
        public ToastNotification Toast { get; } = toast;
        public Border Root { get; } = root;
        public Border ProgressFill { get; } = progressFill;
        public DispatcherQueueTimer Timer { get; } = timer;
        public Storyboard? ProgressStoryboard { get; set; }
        public DateTimeOffset StartedAtUtc { get; set; }
        public double RemainingMs { get; set; }
        public bool IsPaused { get; set; }
        public bool IsDismissing { get; set; }
    }
}
