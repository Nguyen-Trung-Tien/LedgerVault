using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class AssetsPage : Page, IPageShortcutTarget
{
    public AssetsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;

    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();

    public AssetsPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<AssetsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += async (_, _) =>
        {
            _loc.LanguageChanged -= OnLanguageChanged;
            _loc.LanguageChanged += OnLanguageChanged;
            ApplyLocalizedText();
            await ViewModel.LoadAsync();
        };
        Unloaded += OnUnloaded;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Assets", "Net Worth & Asset Tracker");
        PageShell.Subtitle = _loc.GetString("Assets.Subtitle", "Portfolio allocation, manual gold/stock price updates, and unrealized P&L.");
        RefreshText.Text = _loc.GetString("Common.Refresh", "Refresh");
        AllocationHeading.Text = _loc.GetString("Assets.AllocationHeading", "Asset Class Allocation");
        TotalAssetsCard.Label = _loc.GetString("Assets.TotalPortfolio", "TOTAL PORTFOLIO VALUE");
        PnlCard.Label = _loc.GetString("Assets.UnrealizedPnl", "UNREALIZED P&L");
        HoldingsHeading.Text = _loc.GetString("Assets.HoldingsHeading", "Holdings & Valuations");
        StatePresenter.EmptyTitle = _loc.GetString("Assets.EmptyTitle", "Chưa có tài sản nào");
        StatePresenter.EmptyDescription = _loc.GetString("Assets.EmptyDesc", "Tạo tài khoản tiền mặt, ngân hàng, tiết kiệm, vàng hoặc đầu tư để theo dõi tỷ trọng và lãi/lỗ.");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.LoadAsync();

    private async void OnUpdateValuationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AssetHoldingDisplayItem holding }) return;
        var qtyBox = new NumberBox
        {
            Header = _loc.GetString("Assets.Dialog.Quantity", "Số lượng nắm giữ"),
            Minimum = 0.0001,
            Value = 1
        };
        var priceInput = new Controls.UI.CurrencyInput
        {
            Header = _loc.GetString("Assets.Dialog.UnitPrice", "Đơn giá thị trường hiện tại"),
            CurrencyCode = holding.Currency
        };
        priceInput.SetMinorValue(string.Equals(holding.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? 100 : 1_000_000);

        var panel = new StackPanel { Spacing = 8, MinWidth = 340 };
        panel.Children.Add(qtyBox);
        panel.Children.Add(priceInput);

        var dlg = new ContentDialog
        {
            Title = _loc.Format("Assets.Dialog.UpdateTitle", "Cập nhật giá thị trường — {0}", holding.AccountName),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Lưu"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && !double.IsNaN(qtyBox.Value) && !double.IsInfinity(qtyBox.Value) && qtyBox.Value > 0
            && priceInput.TryParseMinor(out var unitPriceMinor) && unitPriceMinor >= 0)
        {
            await ViewModel.UpdateValuationAsync(holding.AccountId, (decimal)qtyBox.Value, unitPriceMinor);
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
