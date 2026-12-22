using LedgerVault.App.WinUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class DashboardPage : Page
{
    public DashboardViewModel ViewModel { get; }

    public DashboardPage()
    {
        ViewModel = App.Services.GetRequiredService<DashboardViewModel>();
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Diagnostics is null)
        {
            await ViewModel.InitializeAsync();
        }
    }

    private void OnToggleThemeClick(object sender, RoutedEventArgs e)
    {
        if (XamlRoot?.Content is FrameworkElement root)
        {
            root.RequestedTheme = root.RequestedTheme == ElementTheme.Dark
                ? ElementTheme.Light
                : ElementTheme.Dark;
        }
    }

    private async void OnToggleLanguageClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.ToggleLanguageAsync();
    }
}
