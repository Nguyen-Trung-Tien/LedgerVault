using LedgerVault.App.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Controls.Shared;

public sealed record FilterChipOption(string Key, string Label);

/// <summary>
/// Reusable wrapping filter chip bar with Obsidian Vault theme styling.
/// Uses plain Button (single source of truth via SelectedKey) to avoid WinUI ToggleButton
/// VisualState overrides and accidental uncheck flicker when switching status tabs.
/// </summary>
public sealed partial class FilterChipBar : UserControl
{
    private readonly List<Button> _buttons = [];

    public string SelectedKey { get; private set; } = string.Empty;

    public event EventHandler<string>? SelectedKeyChanged;

    public FilterChipBar()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => UpdateChipStyles();
    }

    public void SetOptions(IReadOnlyList<FilterChipOption> options, string? selectedKey = null)
    {
        ChipHost.Children.Clear();
        _buttons.Clear();

        SelectedKey = !string.IsNullOrEmpty(selectedKey)
            ? selectedKey
            : options.FirstOrDefault()?.Key ?? string.Empty;

        var chipStyle = Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("LedgerFilterChipButtonStyle", out var res)
            ? res as Style
            : null;

        foreach (var opt in options)
        {
            var btn = new Button
            {
                Content = opt.Label,
                Tag = opt.Key
            };
            if (chipStyle is not null)
            {
                btn.Style = chipStyle;
            }
            else
            {
                btn.MinHeight = 28;
                btn.Padding = new Thickness(12, 4, 12, 4);
                btn.FontSize = 12;
                btn.CornerRadius = new CornerRadius(4);
                btn.BorderThickness = new Thickness(1);
            }
            btn.Click += OnChipClick;
            _buttons.Add(btn);
            ChipHost.Children.Add(btn);
        }

        UpdateChipStyles();
    }

    public void SelectKey(string key, bool raiseEvent = false)
    {
        var changed = !string.Equals(SelectedKey, key, StringComparison.OrdinalIgnoreCase);
        SelectedKey = key;
        UpdateChipStyles();

        if (raiseEvent && changed)
        {
            SelectedKeyChanged?.Invoke(this, SelectedKey);
        }
    }

    private void OnChipClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button clicked || clicked.Tag is not string key)
        {
            return;
        }

        SelectKey(key, raiseEvent: true);
    }

    private void UpdateChipStyles()
    {
        var theme = ActualTheme;
        var activeBg = ThemeService.ResolveBrush("Brush.Badge.BrassBg", theme);
        var activeFg = ThemeService.ResolveBrush("Brush.Accent.Signature", theme);
        var activeBorder = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        var idleBg = ThemeService.ResolveBrush("Brush.Surface.L1", theme);
        var idleFg = ThemeService.ResolveBrush("Brush.Text.Secondary", theme);
        var idleBorder = ThemeService.ResolveBrush("Brush.Border.Hairline", theme);

        foreach (var btn in _buttons)
        {
            var isSelected = string.Equals(btn.Tag as string, SelectedKey, StringComparison.OrdinalIgnoreCase);
            if (isSelected)
            {
                if (activeBg is Brush ab) btn.Background = ab;
                if (activeFg is Brush af) btn.Foreground = af;
                btn.BorderBrush = activeBorder;
                btn.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            }
            else
            {
                if (idleBg is Brush ib) btn.Background = ib;
                if (idleFg is Brush iff) btn.Foreground = iff;
                if (idleBorder is Brush ibr) btn.BorderBrush = ibr;
                btn.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
            }
        }
    }
}
