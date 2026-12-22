using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class DashboardPage : Page
{
    public DashboardViewModel ViewModel { get; }
    private readonly ThemeService _themeService;
    private readonly LocalizationService _loc;

    public DashboardPage()
    {
        ViewModel = App.Services.GetRequiredService<DashboardViewModel>();
        _themeService = App.Services.GetRequiredService<ThemeService>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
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
            _themeService.ToggleLightDark(root);
        }
    }

    private async void OnToggleLanguageClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.ToggleLanguageAsync();
        _loc.SetLanguage(ViewModel.CurrentLanguage);
    }
}
