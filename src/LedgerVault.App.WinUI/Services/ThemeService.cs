using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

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

    /// <summary>
    /// Resolves a theme-specific Brush from merged ThemeDictionaries matching the given element's ActualTheme,
    /// avoiding the WinUI 3 pitfall where Application.Current.Resources returns the OS theme brush instead.
    /// </summary>
    public static Brush? ResolveBrush(string key, FrameworkElement? element) =>
        ResolveBrush(key, element?.ActualTheme ?? ElementTheme.Default);

    /// <summary>
    /// Resolves a theme-specific Brush from merged ThemeDictionaries matching the given ElementTheme.
    /// </summary>
    public static Brush? ResolveBrush(string key, ElementTheme theme)
    {
        var resources = global::Microsoft.UI.Xaml.Application.Current?.Resources;
        if (resources is null)
        {
            return null;
        }

        var isDark = theme switch
        {
            ElementTheme.Dark => true,
            ElementTheme.Light => false,
            _ => global::Microsoft.UI.Xaml.Application.Current?.RequestedTheme == ApplicationTheme.Dark
        };

        var dictKey = isDark ? "Dark" : "Light";
        var resolved = FindInThemeDictionaries(resources, dictKey, key);
        if (resolved is Brush brush)
        {
            return brush;
        }

        return resources.TryGetValue(key, out var fallback) && fallback is Brush fb ? fb : null;
    }

    public static Color? ResolveColor(string key, FrameworkElement? element) =>
        ResolveBrush(key, element) is SolidColorBrush scb ? scb.Color : null;

    public static Color? ResolveColor(string key, ElementTheme theme) =>
        ResolveBrush(key, theme) is SolidColorBrush scb ? scb.Color : null;

    private static object? FindInThemeDictionaries(ResourceDictionary dictionary, string themeKey, string resourceKey)
    {
        if (dictionary.ThemeDictionaries.TryGetValue(themeKey, out var themeObj)
            && themeObj is ResourceDictionary themeDict
            && themeDict.TryGetValue(resourceKey, out var found))
        {
            return found;
        }

        foreach (var merged in dictionary.MergedDictionaries)
        {
            var nested = FindInThemeDictionaries(merged, themeKey, resourceKey);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
