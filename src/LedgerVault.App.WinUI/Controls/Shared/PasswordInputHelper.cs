using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.Shared;

/// <summary>
/// Wraps a WinUI 3 PasswordBox with a persistent click-to-toggle Show/Hide Eye button
/// styled to match Obsidian Vault (1px border, seamless 6,0,0,6 / 0,6,6,0 corner joining).
/// </summary>
public static class PasswordInputHelper
{
    public static UIElement WrapWithRevealToggle(PasswordBox passwordBox)
    {
        var loc = App.Services.GetService<LocalizationService>();
        var showTooltip = loc?.GetString("Common.ShowPassword", "Hiện mật khẩu") ?? "Hiện mật khẩu";
        var hideTooltip = loc?.GetString("Common.HidePassword", "Ẩn mật khẩu") ?? "Ẩn mật khẩu";

        var outerVisibility = passwordBox.Visibility;
        passwordBox.Visibility = Visibility.Visible;
        passwordBox.PasswordRevealMode = PasswordRevealMode.Hidden;
        passwordBox.CornerRadius = new CornerRadius(6, 0, 0, 6);

        var headerObj = passwordBox.Header;
        passwordBox.Header = null;

        var icon = new FontIcon
        {
            Glyph = "\uE7B3",
            FontSize = 13
        };

        var toggleBtn = new Button
        {
            Content = icon,
            Width = 34,
            MinWidth = 34,
            Height = 32,
            MinHeight = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(0, 6, 6, 0),
            BorderThickness = new Thickness(0, 1, 1, 1),
            VerticalAlignment = VerticalAlignment.Stretch,
            IsTabStop = false
        };

        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("LedgerButtonStyle", out var styleObj)
            && styleObj is Style btnStyle)
        {
            toggleBtn.Style = btnStyle;
            toggleBtn.CornerRadius = new CornerRadius(0, 6, 6, 0);
            toggleBtn.BorderThickness = new Thickness(0, 1, 1, 1);
            toggleBtn.Padding = new Thickness(0);
            toggleBtn.MinWidth = 34;
            toggleBtn.Width = 34;
            toggleBtn.MinHeight = 32;
            toggleBtn.Height = 32;
        }

        AutomationProperties.SetName(toggleBtn, showTooltip);
        ToolTipService.SetToolTip(toggleBtn, showTooltip);

        toggleBtn.Click += (_, _) =>
        {
            var reveal = passwordBox.PasswordRevealMode != PasswordRevealMode.Visible;
            passwordBox.PasswordRevealMode = reveal ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden;
            icon.Glyph = reveal ? "\uED1A" : "\uE7B3";
            var label = reveal ? hideTooltip : showTooltip;
            AutomationProperties.SetName(toggleBtn, label);
            ToolTipService.SetToolTip(toggleBtn, label);
        };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(passwordBox, 0);
        Grid.SetColumn(toggleBtn, 1);
        row.Children.Add(passwordBox);
        row.Children.Add(toggleBtn);

        if (headerObj is string headerText && !string.IsNullOrWhiteSpace(headerText))
        {
            var container = new StackPanel { Spacing = 4, Visibility = outerVisibility };
            container.Children.Add(new TextBlock
            {
                Text = headerText,
                FontSize = 12.5
            });
            container.Children.Add(row);
            return container;
        }

        row.Visibility = outerVisibility;
        return row;
    }
}
