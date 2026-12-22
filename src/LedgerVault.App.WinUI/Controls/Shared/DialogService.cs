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

/// <summary>
/// Async modal dialog and feedback service supporting all 4 Obsidian Vault variants:
/// 1) ConfirmDialog (Standard / Danger)
/// 2) AlertDialog (Warning / Error acknowledgement)
/// 3) SuccessFeedback (Success modal acknowledgement)
/// 4) InfoBar / Toast helper (non-blocking inline banner)
/// </summary>
public sealed class DialogService(LocalizationService loc)
{
    public static void ApplyObsidianDialogStyle(ContentDialog dialog)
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
        }
        if (resources.TryGetValue("LedgerPrimaryButtonStyle", out var primaryStyleObj) && primaryStyleObj is Style primaryStyle)
        {
            dialog.PrimaryButtonStyle = primaryStyle;
        }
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

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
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
        await dialog.ShowAsync();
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
        await dialog.ShowAsync();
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

    private static StackPanel BuildDialogBody(string glyph, string accentKey, string message, XamlRoot? xamlRoot = null)
    {
        var theme = xamlRoot?.Content is FrameworkElement fe ? fe.ActualTheme : ElementTheme.Default;
        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 18,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0)
        };
        if (ThemeService.ResolveBrush(accentKey, theme) is Brush brush)
        {
            icon.Foreground = brush;
        }

        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (ThemeService.ResolveBrush("Brush.Text.Primary", theme) is Brush textBrush)
        {
            text.Foreground = textBrush;
        }

        var body = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            MaxWidth = 420
        };
        body.Children.Add(icon);
        body.Children.Add(text);
        return body;
    }
}
