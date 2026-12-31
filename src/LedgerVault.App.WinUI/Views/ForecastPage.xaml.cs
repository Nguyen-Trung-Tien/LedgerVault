using System.Globalization;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class ForecastPage : Page, IPageShortcutTarget
{
    public ForecastViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private bool _loaded;

    public ForecastPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<ForecastViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        InitializeComponent();
        BufferBox.SetMinorValue(ViewModel.SafetyBufferMinor);
        ApplyLocalizedText();
        Loaded += async (_, _) =>
        {
            _loc.LanguageChanged -= OnLanguageChanged;
            _loc.LanguageChanged += OnLanguageChanged;
            ApplyLocalizedText();
            _loaded = true;
            await ViewModel.SimulateAsync();
        };
        Unloaded += (_, _) => _loc.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, string lang) =>
        DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    public void OnRefreshShortcut() => _ = ViewModel.SimulateAsync();

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Forecast", "Cashflow Forecast & What-If Simulator");
        PageShell.Subtitle = _loc.GetString("Forecast.Subtitle", "Non-destructive 3–12 month cashflow projections with safety buffer and What-If toggles.");
        ResetBtnText.Text = _loc.GetString("Forecast.Reset", "Reset");
        AddWhatIfText.Text = _loc.GetString("Forecast.AddWhatIf", "Add What-If");
        ScenarioHeading.Text = _loc.GetString("Forecast.ScenarioHeading", "Scenario Controls");
        LiquidCard.Label = _loc.GetString("Forecast.StartingLiquid", "STARTING LIQUID CASH");
        BufferBox.Header = _loc.GetString("Forecast.SafetyBuffer", "Safety Buffer");
        Horizon3Item.Content = _loc.GetString("Forecast.Horizon3", "3 tháng");
        Horizon6Item.Content = _loc.GetString("Forecast.Horizon6", "6 tháng");
        Horizon12Item.Content = _loc.GetString("Forecast.Horizon12", "12 tháng");
        ApplyBtnText.Text = _loc.GetString("Forecast.Apply", "Áp dụng");
        WhatIfHeading.Text = _loc.GetString("Forecast.WhatIfHeading", "WHAT-IF EVENTS (ZERO MUTATION TO LEDGER)");
        ChartHeading.Text = _loc.GetString("Forecast.ChartHeading", "Projected Cumulative Cashflow");
        TableHeading.Text = _loc.GetString("Forecast.TableHeading", "Monthly Breakdown");
        ColHeaderMonth.Text = _loc.GetString("Forecast.ColMonth", "THÁNG");
        ColHeaderIncome.Text = _loc.GetString("Forecast.ColIncome", "THU");
        ColHeaderExpense.Text = _loc.GetString("Forecast.ColExpense", "CHI");
        ColHeaderEnding.Text = _loc.GetString("Forecast.ColEnding", "SỐ DƯ CUỐI");
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _ = ViewModel.SimulateAsync();

    private void OnSafetyBufferChanged(object? sender, long? amountMinor)
    {
        ViewModel.SafetyBufferMinor = Math.Max(0L, amountMinor ?? 0L);
    }
    private async void OnResetWhatIfClick(object sender, RoutedEventArgs e) => await ViewModel.ResetWhatIfAsync();

    private async void OnScenarioChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || ViewModel.IsSimulating)
        {
            return;
        }

        if (ScenarioCombo.SelectedItem is Application.Interfaces.ForecastScenarioSummary selected)
        {
            ViewModel.SelectedScenario = selected;
            ViewModel.CanDeleteSelectedScenario = !selected.IsBaseline;

            // UI-P0-09: Load persisted HorizonMonths & SafetyBufferMinor of the selected scenario
            ViewModel.HorizonMonths = Math.Clamp(selected.HorizonMonths, 3, 12);
            ViewModel.SafetyBufferMinor = Math.Max(0L, selected.SafetyBufferMinor);
            BufferBox.SetMinorValue(ViewModel.SafetyBufferMinor);

            var targetHorizonTag = ViewModel.HorizonMonths.ToString(System.Globalization.CultureInfo.InvariantCulture);
            for (var i = 0; i < HorizonCombo.Items.Count; i++)
            {
                if (HorizonCombo.Items[i] is ComboBoxItem cbi && string.Equals(cbi.Tag as string, targetHorizonTag, StringComparison.Ordinal))
                {
                    HorizonCombo.SelectedIndex = i;
                    break;
                }
            }

            await ViewModel.SimulateAsync();
        }
    }

    private async void OnCreateScenarioClick(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Header = _loc.GetString("Forecast.ScenarioNameField", "Tên kịch bản"),
            PlaceholderText = _loc.GetString("Forecast.ScenarioNamePlaceholder", "VD: Mua nhà 2027 / Đổi việc")
        };

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Forecast.NewScenarioTitle", "Tạo kịch bản dự báo mới"),
            Content = nameBox,
            PrimaryButtonText = _loc.GetString("Common.Add", "Thêm"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);
        nameBox.TextChanged += (_, _) => dlg.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            await ViewModel.CreateScenarioAsync(nameBox.Text.Trim());
        }
    }

    private async void OnDeleteScenarioClick(object sender, RoutedEventArgs e)
    {
        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Forecast.DeleteScenarioTitle", "Xóa kịch bản?"),
            _loc.GetString("Forecast.DeleteScenarioMsg", "Thao tác này sẽ xóa vĩnh viễn kịch bản giả định đang chọn."),
            DialogVariant.Danger);
        if (ok)
        {
            await ViewModel.DeleteSelectedScenarioAsync();
        }
    }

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
        if (!_loaded || ViewModel.IsSimulating)
        {
            return;
        }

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
        var nameBox = new TextBox
        {
            Header = _loc.GetString("Forecast.Dialog.EventName", "Tên sự kiện giả định"),
            PlaceholderText = _loc.GetString("Forecast.Dialog.EventNamePlaceholder", "Ví dụ: Mua laptop / Thưởng Tết")
        };
        var kindCombo = new ComboBox
        {
            Header = _loc.GetString("Forecast.Dialog.EventType", "Loại sự kiện"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        kindCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("QuickTx.Expense", "Chi tiêu"), Tag = ScenarioItemKind.Expense });
        kindCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("QuickTx.Income", "Thu nhập"), Tag = ScenarioItemKind.Income });
        kindCombo.Items.Add(new ComboBoxItem { Content = _loc.GetString("Forecast.Dialog.Installment", "Trả góp"), Tag = ScenarioItemKind.Installment });
        kindCombo.SelectedIndex = 0;

        var amtInput = new Controls.UI.CurrencyInput
        {
            Header = _loc.GetString("Forecast.Dialog.MonthlyAmount", "Số tiền mỗi tháng"),
            CurrencyCode = ViewModel.BaseCurrency,
            ShowQuickChips = true
        };
        amtInput.SetMinorValue(5_000_000);

        var startMonthBox = new Controls.UI.SmartMonthInput
        {
            Header = _loc.GetString("Forecast.Dialog.StartMonth", "Tháng bắt đầu (YYYY-MM)"),
            MonthKey = DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture)
        };

        var durBox = new Controls.UI.SmartNumberInput
        {
            Header = _loc.GetString("Forecast.Dialog.DurationMonths", "Số tháng áp dụng"),
            Minimum = 1,
            Maximum = 12,
            DefaultValue = 1,
            IsInteger = true,
            Value = 1,
            Suffix = "T"
        };
        durBox.SetPresets(1, 3, 6, 12);

        var panel = new StackPanel { Spacing = 8, MinWidth = 540, MaxWidth = 620 };
        panel.Children.Add(DialogService.CreateTwoColumnRow(nameBox, kindCombo));
        panel.Children.Add(amtInput);
        panel.Children.Add(DialogService.CreateTwoColumnRow(startMonthBox, durBox));

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Forecast.AddWhatIf", "Thêm kịch bản giả định"),
            Content = DialogService.WrapInAdaptiveScroll(panel, XamlRoot),
            PrimaryButtonText = _loc.GetString("Common.Add", "Thêm"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg, DialogSize.Medium);

        nameBox.TextChanged += (_, _) => dlg.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && !string.IsNullOrWhiteSpace(nameBox.Text)
            && amtInput.TryParseMinor(out var amountMinor) && amountMinor > 0)
        {
            var kind = (kindCombo.SelectedItem as ComboBoxItem)?.Tag is ScenarioItemKind k ? k : ScenarioItemKind.Expense;
            await ViewModel.AddWhatIfItemAsync(
                nameBox.Text.Trim(),
                kind,
                amountMinor,
                startMonthBox.MonthKey,
                Math.Clamp(durBox.IntValue, 1, 12));
        }
    }
}
