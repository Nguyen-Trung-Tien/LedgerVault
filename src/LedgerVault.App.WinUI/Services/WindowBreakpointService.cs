namespace LedgerVault.App.WinUI.Services;

public enum WindowBreakpoint
{
    /// <summary>760px – 1023px (Windows 11 50% Snap / High DPI compact screens)</summary>
    Narrow = 0,
    /// <summary>1024px – 1199px (Icon rail + stacked/overlay detail)</summary>
    Compact = 1,
    /// <summary>1200px – 1439px (Expanded nav 220px + asymmetric 2-pane)</summary>
    Medium = 2,
    /// <summary>&gt;= 1440px (Expanded nav 240px + asymmetric 2-pane + MaxWidth guard)</summary>
    Expanded = 3
}

public sealed class WindowBreakpointService
{
    public const double NarrowMaxExclusive = 1024.0;
    public const double CompactMaxExclusive = 1200.0;
    public const double MediumMaxExclusive = 1440.0;

    public WindowBreakpoint Current { get; private set; } = WindowBreakpoint.Expanded;
    public double LogicalWidth { get; private set; } = 1440.0;

    public bool IsNarrowOrCompact => Current is WindowBreakpoint.Narrow or WindowBreakpoint.Compact;

    public event EventHandler<WindowBreakpoint>? BreakpointChanged;

    public static WindowBreakpoint Resolve(double logicalWidth)
    {
        if (logicalWidth < NarrowMaxExclusive)
        {
            return WindowBreakpoint.Narrow;
        }

        if (logicalWidth < CompactMaxExclusive)
        {
            return WindowBreakpoint.Compact;
        }

        if (logicalWidth < MediumMaxExclusive)
        {
            return WindowBreakpoint.Medium;
        }

        return WindowBreakpoint.Expanded;
    }

    public void UpdateWidth(double logicalWidth)
    {
        if (logicalWidth <= 0 || double.IsNaN(logicalWidth) || double.IsInfinity(logicalWidth))
        {
            return;
        }

        LogicalWidth = logicalWidth;
        var next = Resolve(logicalWidth);
        if (next != Current)
        {
            Current = next;
            BreakpointChanged?.Invoke(this, next);
        }
    }
}
