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
            "Navigation shell is ready for this module and full vertical slice implementation will land in Phase 4.");
    }
}
