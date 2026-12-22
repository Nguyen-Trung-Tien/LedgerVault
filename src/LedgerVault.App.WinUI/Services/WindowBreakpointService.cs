namespace LedgerVault.App.WinUI.Services;

public enum WindowBreakpoint
{
    /// <summary>640px – 819px (Windows 11 50% Snap on 1280px+ screens)</summary>
    UltraCompact = 0,
    /// <summary>820px – 1099px (Icon rail + stacked/overlay detail)</summary>
    Compact = 1,
    /// <summary>1100px – 1399px (Expanded nav 220px + asymmetric 2-pane)</summary>
    Medium = 2,
    /// <summary>&gt;= 1400px (Expanded nav 240px + asymmetric 2-pane + MaxWidth guard)</summary>
    Expanded = 3
}

public sealed class WindowBreakpointService
{
    public const double UltraCompactMaxExclusive = 820.0;
    public const double CompactMaxExclusive = 1100.0;
    public const double MediumMaxExclusive = 1400.0;

    public WindowBreakpoint Current { get; private set; } = WindowBreakpoint.Expanded;
    public double LogicalWidth { get; private set; } = 1400.0;

    public bool IsUltraCompact => Current == WindowBreakpoint.UltraCompact;
    public bool IsNarrowOrCompact => Current is WindowBreakpoint.UltraCompact or WindowBreakpoint.Compact;

    public event EventHandler<WindowBreakpoint>? BreakpointChanged;

    public static WindowBreakpoint Resolve(double logicalWidth)
    {
        if (logicalWidth < UltraCompactMaxExclusive)
        {
            return WindowBreakpoint.UltraCompact;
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
