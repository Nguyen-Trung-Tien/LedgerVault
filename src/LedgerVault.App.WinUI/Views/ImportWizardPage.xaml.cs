using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class ImportWizardPage : Page
{
    public ImportWizardViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly IVaultService _vaultService;

    public ImportWizardPage()
    {
        ViewModel = App.Services.GetRequiredService<ImportWizardViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        InitializeComponent();
        ApplyLocalizedText();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadMetadataAsync();
        if (ViewModel.Accounts.Count > 0 && TargetAccountCombo.SelectedIndex < 0) TargetAccountCombo.SelectedIndex = 0;
        if (ViewModel.Accounts.Count > 1 && OffsetAccountCombo.SelectedIndex < 0) OffsetAccountCombo.SelectedIndex = 1;
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Import", "Statement Import & Auto-Rules");
        PageShell.Subtitle = _loc.GetString("Import.Subtitle", "CSV bank statement import with SHA-256 deduplication, 100ms ReDoS-safe Auto-Rules & background execution.");
        AddRuleText.Text = _loc.GetString("Import.AddRule", "Add Rule");
        PreviewBtnText.Text = _loc.GetString("Import.Preview", "Preview CSV");
        CommitBtnText.Text = _loc.GetString("Import.Commit", "Import Rows");
        CancelBtnText.Text = _loc.GetString("Common.Cancel", "Cancel");

        Step1Heading.Text = _loc.GetString("Import.Step1Heading", "1. CSV File & Column Mapping");
        FilePathBox.Header = _loc.GetString("Import.FilePath", "CSV File Path");
        FilePathBox.PlaceholderText = @"C:\path\to\bank-statement.csv";
        DelimiterBox.Header = _loc.GetString("Import.Delimiter", "Delimiter");
        DateColBox.Header = _loc.GetString("Import.DateCol", "Date Col");
        DescColBox.Header = _loc.GetString("Import.DescCol", "Desc Col");
        AmtColBox.Header = _loc.GetString("Import.AmountCol", "Amount Col");
        SkipRowsBox.Header = _loc.GetString("Import.SkipRows", "Skip Rows");
        TargetAccountCombo.Header = _loc.GetString("Import.TargetAccount", "Target Bank/Wallet Account");
        OffsetAccountCombo.Header = _loc.GetString("Import.OffsetAccount", "Offset Expense/Income Account");
        Step3Heading.Text = _loc.GetString("Import.Step3Heading", "2. Preview & Deduplication");
        RulesHeading.Text = _loc.GetString("Import.RulesHeading", "Auto-Categorization Rules");
        BrowseCsvText.Text = _loc.GetString("Import.BrowseFile", "Chọn file");
        RulesSubtitle.Text = _loc.GetString("Import.RulesSubtitle", "Matched in priority order during preview. Regex rules enforce a strict 100ms timeout.");
    }

    private async void OnBrowseCsvClick(object sender, RoutedEventArgs e)
    {
        if (MainWindow.CurrentInstance is null)
        {
            return;
        }

        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".csv");
        picker.FileTypeFilter.Add(".txt");

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.CurrentInstance);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            ViewModel.FilePath = file.Path;
        }
    }

    private async void OnCommitImportClick(object sender, RoutedEventArgs e)
    {
        if (TargetAccountCombo.SelectedItem is AccountSummary target && OffsetAccountCombo.SelectedItem is AccountSummary offset)
        {
            await ViewModel.CommitAsync(target.Account.Id, offset.Account.Id);
        }
    }

    private async void OnAddAutoRuleClick(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox { Header = "Rule Name", PlaceholderText = "Grab / Coffee" };
        var patternBox = new TextBox { Header = "Pattern", PlaceholderText = "GRAB|HIGHLANDS" };
        var opCombo = new ComboBox { Header = "Operator", HorizontalAlignment = HorizontalAlignment.Stretch };
        opCombo.Items.Add(MatchOperator.Contains);
        opCombo.Items.Add(MatchOperator.Equals);
        opCombo.Items.Add(MatchOperator.Regex);
        opCombo.SelectedIndex = 0;

        var catCombo = new ComboBox
        {
            Header = "Target Category",
            ItemsSource = ViewModel.Categories,
            DisplayMemberPath = "Name",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (ViewModel.Categories.Count > 0) catCombo.SelectedIndex = 0;

        var panel = new StackPanel { Spacing = 10, MinWidth = 360 };
        panel.Children.Add(nameBox);
        panel.Children.Add(opCombo);
        panel.Children.Add(patternBox);
        panel.Children.Add(catCombo);

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Import.AddRule", "Add Auto-Rule"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Save", "Save"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && catCombo.SelectedItem is LedgerVault.Domain.Entities.Category cat)
        {
            var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            await ViewModel.SaveRuleAsync(new SaveAutoRuleRequest(
                vaultId, null, nameBox.Text, 10, MatchField.Description,
                (MatchOperator)opCombo.SelectedItem, patternBox.Text, cat.Id, true));
        }
    }

    private async void OnDeleteRuleClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            await ViewModel.DeleteRuleAsync(id);
        }
    }
}
