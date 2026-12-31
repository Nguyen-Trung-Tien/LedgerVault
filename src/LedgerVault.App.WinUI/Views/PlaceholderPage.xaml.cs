using LedgerVault.App.WinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LedgerVault.App.WinUI.Views;

public sealed record PlaceholderNavArgs(string Title, string Glyph);

public sealed partial class PlaceholderPage : Page
{
    private readonly LocalizationService _loc;

    public PlaceholderPage()
    {
        _loc = App.Services.GetRequiredService<LocalizationService>();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PlaceholderNavArgs args)
        {
            ModuleTitle.Text = args.Title;
            ModuleIcon.Glyph = args.Glyph;
        }
        ModuleDescription.Text = _loc.GetString(
            "Placeholder.Description",
            "Tính năng này hiện chưa khả dụng trong phiên bản hiện tại.");
        BackToDashboardButton.Content = _loc.GetString(
            "Placeholder.BackToDashboard",
            "Quay về Tổng quan");
    }

    private void OnBackToDashboardClick(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        MainWindow.CurrentInstance?.NavigateToTag("dashboard");
    }
}
