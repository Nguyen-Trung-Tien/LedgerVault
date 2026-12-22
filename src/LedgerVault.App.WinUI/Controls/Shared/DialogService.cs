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
/// Async modal dialog service supporting Standard / Danger / Alert / Success variants
/// and Dirty State Guard confirmations (0 emoji, 100% Fluent icons).
/// </summary>
public sealed class DialogService(LocalizationService loc)
{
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

        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 18,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0)
        };
        if (global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(accentKey, out var brushObj)
            && brushObj is Brush brush)
        {
            icon.Foreground = brush;
        }

        var body = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            MaxWidth = 420
        };
        body.Children.Add(icon);
        body.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        });

        var dialog = new ContentDialog
        {
            Title = title,
            Content = body,
            PrimaryButtonText = confirmText ?? loc.GetString("Common.Confirm", "Confirm"),
            CloseButtonText = cancelText ?? loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = defaultBtn,
            XamlRoot = xamlRoot
        };

        if (variant == DialogVariant.Danger
            && global::Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("LedgerDangerButtonStyle", out var dangerStyleObj)
            && dangerStyleObj is Style dangerStyle)
        {
            dialog.PrimaryButtonStyle = dangerStyle;
        }

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public async Task<bool> ConfirmDiscardDirtyAsync(XamlRoot xamlRoot) =>
        await ConfirmAsync(
            xamlRoot,
            loc.GetString("Dialog.DirtyTitle", "Unsaved Changes"),
            loc.GetString("Dialog.DirtyMessage", "You have unsaved changes. Discard them and continue?"),
            DialogVariant.Danger,
            loc.GetString("Dialog.Discard", "Discard"),
            loc.GetString("Dialog.KeepEditing", "Keep Editing"));
}
