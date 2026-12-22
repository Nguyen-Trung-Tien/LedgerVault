using Microsoft.UI.Xaml;

namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Manages Light / Dark / Follow System theme mode cleanly across Window chrome and root element.
/// </summary>
public sealed class ThemeService
{
    public string CurrentThemeMode { get; private set; } = "System";

    public event EventHandler<ElementTheme>? ThemeApplied;

    public ElementTheme ResolveElementTheme(string themeMode) => themeMode switch
    {
        "Light" => ElementTheme.Light,
        "Dark" => ElementTheme.Dark,
        _ => ElementTheme.Default
    };

    public void ApplyTheme(FrameworkElement root, string themeMode)
    {
        CurrentThemeMode = themeMode is "Light" or "Dark" ? themeMode : "System";
        var resolved = ResolveElementTheme(CurrentThemeMode);
        root.RequestedTheme = resolved;
        ThemeApplied?.Invoke(this, resolved);
    }

    public string ToggleLightDark(FrameworkElement root)
    {
        var currentlyDark = root.ActualTheme == ElementTheme.Dark;
        var next = currentlyDark ? "Light" : "Dark";
        ApplyTheme(root, next);
        return next;
    }
}
