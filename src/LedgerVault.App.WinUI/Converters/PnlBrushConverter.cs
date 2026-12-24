using LedgerVault.App.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Converters;

public sealed class PnlBrushConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, string language)
    {
        var isNegative = value is bool b && b;
        var key = isNegative ? "Brush.Status.Expense" : "Brush.Status.Income";
        var theme = MainWindow.CurrentInstance?.Content is FrameworkElement fe
            ? fe.ActualTheme
            : ElementTheme.Default;
        return ThemeService.ResolveBrush(key, theme);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
