using System.Globalization;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class ForecastPage : Page
{
    public ForecastViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private bool _loaded;

    public ForecastPage()
    {
        ViewModel = App.Services.GetRequiredService<ForecastViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += async (_, _) =>
        {
            _loaded = true;
            await ViewModel.SimulateAsync();
        };
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Forecast", "Cashflow Forecast & What-If Simulator");
        PageShell.Subtitle = _loc.GetString("Forecast.Subtitle", "Non-destructive 3–12 month cashflow projections with safety buffer and What-If toggles.");
        ResetBtnText.Text = _loc.GetString("Forecast.Reset", "Reset");
        AddWhatIfText.Text = _loc.GetString("Forecast.AddWhatIf", "Add What-If");
        ScenarioHeading.Text = _loc.GetString("Forecast.ScenarioHeading", "Scenario Controls");
        LiquidCard.Label = _loc.GetString("Forecast.StartingLiquid", "STARTING LIQUID CASH");
        BufferBox.Header = _loc.GetString("Forecast.SafetyBuffer", "Safety Buffer");
        WhatIfHeading.Text = _loc.GetString("Forecast.WhatIfHeading", "WHAT-IF EVENTS (ZERO MUTATION TO LEDGER)");
        ChartHeading.Text = _loc.GetString("Forecast.ChartHeading", "Projected Cumulative Cashflow");
        TableHeading.Text = _loc.GetString("Forecast.TableHeading", "Monthly Breakdown");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.SimulateAsync();
    private async void OnResetWhatIfClick(object sender, RoutedEventArgs e) => await ViewModel.ResetWhatIfAsync();

    private async void OnHorizonChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        if (HorizonCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var m))
        {
            ViewModel.HorizonMonths = m;
            await ViewModel.SimulateAsync();
        }
    }

    private async void OnWhatIfToggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch { Tag: string id } sw)
        {
            await ViewModel.ToggleItemAsync(id, sw.IsOn);
        }
    }

    private async void OnDeleteWhatIfClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            await ViewModel.DeleteWhatIfItemAsync(id);
        }
    }

    private async void OnAddWhatIfClick(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox { Header = "Event Name", PlaceholderText = "Buy Laptop / Year-end Bonus" };
        var kindCombo = new ComboBox { Header = "Kind", HorizontalAlignment = HorizontalAlignment.Stretch };
        kindCombo.Items.Add(ScenarioItemKind.Expense);
        kindCombo.Items.Add(ScenarioItemKind.Income);
        kindCombo.Items.Add(ScenarioItemKind.Installment);
        kindCombo.SelectedIndex = 0;

        var amtBox = new NumberBox { Header = "Monthly Amount", Minimum = 1, Value = 5_000_000 };
        var durBox = new NumberBox { Header = "Duration (months)", Minimum = 1, Maximum = 12, Value = 1 };

        var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
        panel.Children.Add(nameBox);
        panel.Children.Add(kindCombo);
        panel.Children.Add(amtBox);
        panel.Children.Add(durBox);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Forecast.AddWhatIf", "Add What-If Event"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Add"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            var startMonth = DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            await ViewModel.AddWhatIfItemAsync(
                nameBox.Text.Trim(),
                (ScenarioItemKind)kindCombo.SelectedItem,
                (long)Math.Round(amtBox.Value),
                startMonth,
                (int)Math.Round(durBox.Value));
        }
    }
}
