using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Controls.UI;

public sealed partial class LedgerDoubleLineRule : UserControl
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(LedgerDoubleLineRule), new PropertyMetadata(string.Empty, OnTextChanged));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(LedgerDoubleLineRule), new PropertyMetadata(string.Empty, OnTextChanged));

    public LedgerDoubleLineRule()
    {
        InitializeComponent();
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LedgerDoubleLineRule rule)
        {
            rule.LabelBlock.Text = rule.Label ?? string.Empty;
            rule.ValueBlock.Text = rule.Value ?? string.Empty;
            var hasContent = !string.IsNullOrWhiteSpace(rule.Label) || !string.IsNullOrWhiteSpace(rule.Value);
            rule.TotalRowGrid.Visibility = hasContent ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
