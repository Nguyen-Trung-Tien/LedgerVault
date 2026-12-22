using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace LedgerVault.App.WinUI.Converters;

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility v && v != Visibility.Visible;
}
