using LedgerVault.App.WinUI.Controls.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.Shared;

/// <summary>
/// Convenience factory for creating Obsidian Vault password and PIN inputs in code-behind dialogs.
/// </summary>
public static class PasswordInputHelper
{
    public static VaultPasswordBox CreatePasswordInput(
        string header,
        string? placeholder = null,
        int minLength = 0,
        bool showStrengthMeter = false,
        string leadingGlyph = "\uE8D7")
    {
        return new VaultPasswordBox
        {
            Header = header,
            PlaceholderText = placeholder ?? string.Empty,
            MinLength = minLength,
            ShowStrengthMeter = showStrengthMeter,
            LeadingGlyph = leadingGlyph
        };
    }

    public static PinCodeInput CreatePinInput(string header, bool isCompact = true)
    {
        return new PinCodeInput
        {
            Header = header,
            IsCompact = isCompact
        };
    }

    /// <summary>
    /// Legacy adapter: wraps a WinUI 3 PasswordBox inside a seamless VaultPasswordBox-styled shell.
    /// Prefer <see cref="VaultPasswordBox"/> or <see cref="PinCodeInput"/> directly for new dialogs.
    /// </summary>
    public static UIElement WrapWithRevealToggle(PasswordBox passwordBox)
    {
        var wrapped = new VaultPasswordBox
        {
            Header = passwordBox.Header as string ?? string.Empty,
            PlaceholderText = passwordBox.PlaceholderText ?? string.Empty,
            MaxLength = passwordBox.MaxLength,
            Visibility = passwordBox.Visibility
        };
        wrapped.PasswordChanged += (_, pw) => passwordBox.Password = pw;
        return wrapped;
    }
}
