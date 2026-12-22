using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class AssetsPage : Page
{
    public AssetsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;

    public AssetsPage()
    {
        ViewModel = App.Services.GetRequiredService<AssetsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += async (_, _) => await ViewModel.LoadAsync();
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Assets", "Net Worth & Asset Tracker");
        PageShell.Subtitle = _loc.GetString("Assets.Subtitle", "Portfolio allocation, manual gold/stock price updates, and unrealized P&L.");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Refresh");
        AllocationHeading.Text = _loc.GetString("Assets.AllocationHeading", "Asset Class Allocation");
        TotalAssetsCard.Label = _loc.GetString("Assets.TotalPortfolio", "TOTAL PORTFOLIO VALUE");
        PnlCard.Label = _loc.GetString("Assets.UnrealizedPnl", "UNREALIZED P&L");
        HoldingsHeading.Text = _loc.GetString("Assets.HoldingsHeading", "Holdings & Valuations");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();

    private async void OnUpdateValuationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AssetHoldingDisplayItem holding }) return;

        var qtyBox = new NumberBox { Header = "Quantity (units)", Minimum = 0.0001, Value = 1 };
        var priceBox = new NumberBox { Header = "Unit Price (minor units)", Minimum = 0, Value = 1_000_000 };
        var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
        panel.Children.Add(qtyBox);
        panel.Children.Add(priceBox);

        var dlg = new ContentDialog
        {
            Title = $"Update Market Price — {holding.AccountName}",
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Save"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.UpdateValuationAsync(holding.AccountId, (decimal)qtyBox.Value, (long)Math.Round(priceBox.Value));
        }
    }

    private async void OnDeleteValuationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AssetHoldingDisplayItem holding })
        {
            return;
        }

        var confirmed = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Assets.DeleteValuationTitle", "Xóa định giá thủ công?"),
            string.Format(
                _loc.GetString("Assets.DeleteValuationMessage", "Xóa toàn bộ lịch sử định giá thủ công của \"{0}\" để quay về giá trị sổ sách gốc?"),
                holding.AccountName),
            DialogVariant.Danger);

        if (confirmed)
        {
            await ViewModel.DeleteValuationsAsync(holding.AccountId);
        }
    }
}
