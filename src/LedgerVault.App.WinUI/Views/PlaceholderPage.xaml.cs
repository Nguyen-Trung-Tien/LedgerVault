using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LedgerVault.App.WinUI.Views;

public sealed record PlaceholderNavArgs(string Title, string Glyph);

public sealed partial class PlaceholderPage : Page
{
    public PlaceholderPage()
    {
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
    }
}
