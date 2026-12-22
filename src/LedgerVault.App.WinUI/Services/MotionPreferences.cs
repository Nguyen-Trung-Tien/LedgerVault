using Windows.UI.ViewManagement;

namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Central motion duration policy (150-250ms CubicEase).
/// Automatically collapses all durations to 0ms when OS "Reduce Motion" is enabled.
/// </summary>
public sealed class MotionPreferences
{
    private readonly UISettings _uiSettings = new();

    public bool IsReducedMotion => !_uiSettings.AnimationsEnabled;

    public TimeSpan TabIndicatorDuration => IsReducedMotion ? TimeSpan.Zero : TimeSpan.FromMilliseconds(160);
    public TimeSpan PanelSlideDuration => IsReducedMotion ? TimeSpan.Zero : TimeSpan.FromMilliseconds(220);
    public TimeSpan VaultTransitionDuration => IsReducedMotion ? TimeSpan.Zero : TimeSpan.FromMilliseconds(240);
    public TimeSpan StateSwapDuration => IsReducedMotion ? TimeSpan.Zero : TimeSpan.FromMilliseconds(150);
    public TimeSpan PressFeedbackDuration => IsReducedMotion ? TimeSpan.Zero : TimeSpan.FromMilliseconds(120);
}
