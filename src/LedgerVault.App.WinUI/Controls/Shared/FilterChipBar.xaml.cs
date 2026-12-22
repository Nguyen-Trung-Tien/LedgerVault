using LedgerVault.App.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Controls.Shared;

public sealed record FilterChipOption(string Key, string Label);

/// <summary>
/// Reusable wrapping filter chip bar with Obsidian Vault theme styling.
/// </summary>
public sealed partial class FilterChipBar : UserControl
{
    private readonly List<ToggleButton> _buttons = [];
    private bool _suppressEvent;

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

        SelectedKey = selectedKey ?? options.FirstOrDefault()?.Key ?? string.Empty;

        foreach (var opt in options)
        {
            var btn = new ToggleButton
            {
                Content = opt.Label,
                Tag = opt.Key,
                MinHeight = 28,
                Padding = new Thickness(12, 4, 12, 4),
                FontSize = 12,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                IsChecked = string.Equals(opt.Key, SelectedKey, StringComparison.OrdinalIgnoreCase)
            };
            btn.Click += OnChipClick;
            _buttons.Add(btn);
            ChipHost.Children.Add(btn);
        }

        UpdateChipStyles();
    }

    public void SelectKey(string key, bool raiseEvent = false)
    {
        SelectedKey = key;
        _suppressEvent = true;
        try
        {
            foreach (var btn in _buttons)
            {
                btn.IsChecked = string.Equals(btn.Tag as string, key, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            _suppressEvent = false;
        }

        UpdateChipStyles();
        if (raiseEvent)
        {
            SelectedKeyChanged?.Invoke(this, SelectedKey);
        }
    }

    private void OnChipClick(object sender, RoutedEventArgs e)
    {
        if (_suppressEvent || sender is not ToggleButton clicked || clicked.Tag is not string key)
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
        var activeBorder = ThemeService.ResolveBrush("Brush.Accent.Signature", theme);
        var idleBg = ThemeService.ResolveBrush("Brush.Surface.L1", theme);
        var idleFg = ThemeService.ResolveBrush("Brush.Text.Secondary", theme);
        var idleBorder = ThemeService.ResolveBrush("Brush.Border.Hairline", theme);

        foreach (var btn in _buttons)
        {
            var isSelected = btn.IsChecked == true;
            if (isSelected)
            {
                if (activeBg is Brush ab) btn.Background = ab;
                if (activeFg is Brush af) btn.Foreground = af;
                if (activeBorder is Brush abr) btn.BorderBrush = abr;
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
