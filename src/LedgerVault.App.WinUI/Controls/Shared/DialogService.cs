using LedgerVault.App.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Controls.Shared;

public enum DialogVariant
{
    Standard,
    Danger,
    Alert,
    Success
}

public enum DialogSize
{
    /// <summary>Default confirm / simple 1-3 field dialog (max 548px).</summary>
    Compact,
    /// <summary>2-column form modal (max 680px) to eliminate vertical scrolling.</summary>
    Medium,
    /// <summary>Split-pane / multi-row builder modal (max 880px).</summary>
    Wide
}

/// <summary>
/// Async modal dialog and feedback service supporting all 4 Obsidian Vault variants:
/// 1) ConfirmDialog (Standard / Danger)
/// 2) AlertDialog (Warning / Error acknowledgement)
/// 3) SuccessFeedback (Success modal acknowledgement)
/// 4) InfoBar / Toast helper (non-blocking inline banner)
/// </summary>
public sealed class DialogService(LocalizationService loc)
{
    private static readonly SemaphoreSlim DialogGate = new(1, 1);

    /// <summary>
    /// Displays a <see cref="ContentDialog"/> exclusively, waiting if another modal is currently closing.
    /// Prevents WinUI 3 COMException ("Only a single ContentDialog can be open at any time").
    /// </summary>
    public static async Task<ContentDialogResult> ShowExclusiveAsync(ContentDialog dialog)
    {
        await DialogGate.WaitAsync();
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            DialogGate.Release();
        }
    }

    /// <summary>
    /// Attempts to show a <see cref="ContentDialog"/> only if no other modal is currently open.
    /// Ideal for keyboard shortcuts (Ctrl+N, Ctrl+K) to avoid queuing or crashing on rapid double-presses.
    /// </summary>
    public static async Task<ContentDialogResult?> TryShowExclusiveAsync(ContentDialog dialog)
    {
        if (!await DialogGate.WaitAsync(0))
        {
            return null;
        }

        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            DialogGate.Release();
        }
    }

    public static void ApplyObsidianDialogStyle(ContentDialog dialog, DialogSize size = DialogSize.Compact)
    {
        if (dialog.XamlRoot?.Content is FrameworkElement rootElement)
        {
            dialog.RequestedTheme = rootElement.ActualTheme;
        }

        var resources = global::Microsoft.UI.Xaml.Application.Current.Resources;
        if (resources.TryGetValue("ObsidianContentDialogStyle", out var styleObj) && styleObj is Style style)
        {
            dialog.Style = style;
        }
        if (resources.TryGetValue("Radius.LG", out var radiusObj) && radiusObj is CornerRadius radius)
        {
            dialog.CornerRadius = radius;
        }
        if (resources.TryGetValue("LedgerButtonStyle", out var closeStyleObj) && closeStyleObj is Style closeStyle)
        {
            dialog.CloseButtonStyle = closeStyle;
            dialog.SecondaryButtonStyle = closeStyle;
        }
        if (resources.TryGetValue("LedgerPrimaryButtonStyle", out var primaryStyleObj) && primaryStyleObj is Style primaryStyle)
        {
            dialog.PrimaryButtonStyle = primaryStyle;
        }

        double targetMaxWidth = size switch
        {
            DialogSize.Wide => 880,
            DialogSize.Medium => 680,
            _ => 548
        };

        double targetMaxHeight = 860;
        if (dialog.XamlRoot is { Size.Width: > 0, Size.Height: > 0 } root)
        {
            targetMaxWidth = Math.Min(targetMaxWidth, Math.Max(360, root.Size.Width - 48));
            targetMaxHeight = Math.Max(420, root.Size.Height - 48);
        }

        dialog.Resources["ContentDialogMaxWidth"] = targetMaxWidth;
        dialog.Resources["ContentDialogMaxHeight"] = targetMaxHeight;
        dialog.Resources["ContentDialogPadding"] = new Thickness(20, 16, 20, 16);
        dialog.Resources["ContentDialogTitleMargin"] = new Thickness(0, 0, 0, 10);
    }

    /// <summary>
    /// Creates an equal-width 2-column horizontal row for form modals to keep dialogs compact and scroll-free.
    /// </summary>
    public static Grid CreateTwoColumnRow(UIElement left, UIElement right, double spacing = 12)
    {
        var grid = new Grid { ColumnSpacing = spacing };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn((FrameworkElement)left, 0);
        Grid.SetColumn((FrameworkElement)right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>
    /// Wraps modal content in a safety ScrollViewer whose MaxHeight adapts to the window viewport,
    /// so normal dialogs render without scrollbars while very small displays remain safely scrollable.
    /// </summary>
    public static ScrollViewer WrapInAdaptiveScroll(FrameworkElement content, XamlRoot? xamlRoot, double chromeReserve = 190)
    {
        double maxHeight = 680;
        if (xamlRoot is { Size.Height: > 0 } root)
        {
            maxHeight = Math.Max(300, root.Size.Height - chromeReserve);
        }

        return new ScrollViewer
        {
            Content = content,
            MaxHeight = maxHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }

    public async Task<bool> ConfirmAsync(
        XamlRoot xamlRoot,
        string title,
        string message,
        DialogVariant variant = DialogVariant.Standard,
        string? confirmText = null,
        string? cancelText = null)
    {
        var (glyph, accentKey, defaultBtn) = variant switch
        {
            DialogVariant.Danger => ("\uE74D", "Brush.Status.Expense", ContentDialogButton.Close),
            DialogVariant.Alert => ("\uE7BA", "Brush.Status.Warning", ContentDialogButton.Close),
            DialogVariant.Success => ("\uE930", "Brush.Status.Income", ContentDialogButton.Primary),
            _ => ("\uE946", "Brush.Accent.Brand", ContentDialogButton.Primary)
        };

        var body = BuildDialogBody(glyph, accentKey, message, xamlRoot);

        var dialog = new ContentDialog
        {
            Title = title,
            Content = body,
            PrimaryButtonText = confirmText ?? loc.GetString("Common.Confirm", "Confirm"),
            CloseButtonText = cancelText ?? loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = defaultBtn,
            XamlRoot = xamlRoot
        };

        ApplyObsidianDialogStyle(dialog);

        if (variant == DialogVariant.Danger
            && global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("LedgerDangerButtonStyle", out var dangerStyleObj)
            && dangerStyleObj is Style dangerStyle)
        {
            dialog.PrimaryButtonStyle = dangerStyle;
        }

        return await ShowExclusiveAsync(dialog) == ContentDialogResult.Primary;
    }

    public async Task AlertAsync(
        XamlRoot xamlRoot,
        string title,
        string message,
        string? closeText = null)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = BuildDialogBody("\uE7BA", "Brush.Status.Warning", message, xamlRoot),
            CloseButtonText = closeText ?? loc.GetString("Common.Close", "Close"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot
        };

        ApplyObsidianDialogStyle(dialog);
        await ShowExclusiveAsync(dialog);
    }

    public async Task ShowSuccessAsync(
        XamlRoot xamlRoot,
        string title,
        string message,
        string? closeText = null)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = BuildDialogBody("\uE930", "Brush.Status.Income", message, xamlRoot),
            PrimaryButtonText = closeText ?? loc.GetString("Common.Close", "Close"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot
        };

        ApplyObsidianDialogStyle(dialog);
        await ShowExclusiveAsync(dialog);
    }

    public static void ShowInfoBar(
        InfoBar bar,
        InfoBarSeverity severity,
        string title,
        string message,
        bool isClosable = true)
    {
        bar.Severity = severity;
        bar.Title = title;
        bar.Message = message;
        bar.IsClosable = isClosable;
        bar.IsOpen = true;
    }

    public async Task<bool> ConfirmDiscardDirtyAsync(XamlRoot xamlRoot) =>
        await ConfirmAsync(
            xamlRoot,
            loc.GetString("Dialog.DirtyTitle", "Unsaved Changes"),
            loc.GetString("Dialog.DirtyMessage", "You have unsaved changes. Discard them and continue?"),
            DialogVariant.Danger,
            loc.GetString("Dialog.Discard", "Discard"),
            loc.GetString("Dialog.KeepEditing", "Keep Editing"));

    private static Grid BuildDialogBody(string glyph, string accentKey, string message, XamlRoot? xamlRoot = null)
    {
        var theme = xamlRoot?.Content is FrameworkElement fe ? fe.ActualTheme : ElementTheme.Default;
        var badgeBgKey = accentKey switch
        {
            "Brush.Status.Expense" => "Brush.Badge.ExpenseBg",
            "Brush.Status.Warning" => "Brush.Badge.BrassBg",
            "Brush.Status.Income" => "Brush.Badge.IncomeBg",
            _ => "Brush.Badge.TransferBg"
        };

        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (ThemeService.ResolveBrush(accentKey, theme) is Brush brush)
        {
            icon.Foreground = brush;
        }

        var badge = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Child = icon
        };
        if (ThemeService.ResolveBrush(badgeBgKey, theme) is Brush bgBrush)
        {
            badge.Background = bgBrush;
        }
        if (ThemeService.ResolveBrush("Brush.Border.Hairline", theme) is Brush borderBrush)
        {
            badge.BorderBrush = borderBrush;
        }

        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 20,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (ThemeService.ResolveBrush("Brush.Text.Primary", theme) is Brush textBrush)
        {
            text.Foreground = textBrush;
        }

        var grid = new Grid
        {
            ColumnSpacing = 14,
            MinWidth = 300,
            MaxWidth = 440,
            Margin = new Thickness(0, 2, 0, 2)
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(badge, 0);
        Grid.SetColumn(text, 1);
        grid.Children.Add(badge);
        grid.Children.Add(text);
        return grid;
    }
}
