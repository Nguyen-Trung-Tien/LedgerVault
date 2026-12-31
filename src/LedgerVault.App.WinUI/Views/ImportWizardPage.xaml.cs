using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class ImportWizardPage : Page, IPageShortcutTarget
{
    public ImportWizardViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly IVaultService _vaultService;

    public void OnRefreshShortcut() => _ = ViewModel.LoadMetadataAsync();

    public ImportWizardPage()
    {
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        ViewModel = App.Services.GetRequiredService<ImportWizardViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        InitializeComponent();
        ConfigureColumnInputs();
        ApplyLocalizedText();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        EncodingCombo.SelectedIndex = 0;
        DecimalSepCombo.SelectedIndex = 0;
    }

    private bool _syncingColumns;

    private void ConfigureColumnInputs()
    {
        DateColBox.Minimum = 0;
        DateColBox.Maximum = 20;
        DateColBox.Step = 1;
        DescColBox.Minimum = 0;
        DescColBox.Maximum = 20;
        DescColBox.Step = 1;
        AmtColBox.Minimum = 0;
        AmtColBox.Maximum = 20;
        AmtColBox.Step = 1;
        SkipRowsBox.Minimum = 0;
        SkipRowsBox.Maximum = 10;
        SkipRowsBox.Step = 1;
        SyncColumnInputsFromViewModel();
    }

    private void SyncColumnInputsFromViewModel()
    {
        _syncingColumns = true;
        try
        {
            DateColBox.Value = ViewModel.DateColumnIndex;
            DescColBox.Value = ViewModel.DescriptionColumnIndex;
            AmtColBox.Value = ViewModel.AmountColumnIndex;
            SkipRowsBox.Value = ViewModel.SkipHeaderRows;
        }
        finally
        {
            _syncingColumns = false;
        }
    }

    private void OnColumnMappingChanged(object? sender, decimal _)
    {
        if (_syncingColumns)
        {
            return;
        }

        ViewModel.DateColumnIndex = DateColBox.IntValue;
        ViewModel.DescriptionColumnIndex = DescColBox.IntValue;
        ViewModel.AmountColumnIndex = AmtColBox.IntValue;
        ViewModel.SkipHeaderRows = SkipRowsBox.IntValue;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, string _) => DispatcherQueue.TryEnqueue(ApplyLocalizedText);

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loc.LanguageChanged -= OnLanguageChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        ApplyLocalizedText();
        await ViewModel.LoadMetadataAsync();
        if (ViewModel.Accounts.Count > 0 && TargetAccountCombo.SelectedIndex < 0) TargetAccountCombo.SelectedIndex = 0;
        if (ViewModel.Accounts.Count > 1 && OffsetAccountCombo.SelectedIndex < 0) OffsetAccountCombo.SelectedIndex = 1;
        if (TargetAccountCombo.SelectedItem is AccountSummary initialTarget)
        {
            ViewModel.SelectedTargetAccountId = initialTarget.Account.Id;
            ViewModel.SelectedTargetCurrency = initialTarget.Account.Currency;
        }
        TargetAccountCombo.SelectionChanged -= OnTargetAccountSelectionChanged;
        TargetAccountCombo.SelectionChanged += OnTargetAccountSelectionChanged;
    }

    private void OnTargetAccountSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TargetAccountCombo.SelectedItem is AccountSummary target)
        {
            ViewModel.SelectedTargetAccountId = target.Account.Id;
            ViewModel.SelectedTargetCurrency = target.Account.Currency;
        }
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Nav.Import", "Statement Import & Auto-Rules");
        PageShell.Subtitle = _loc.GetString("Import.Subtitle", "CSV/Excel bank statement import with SHA-256 deduplication, 100ms ReDoS-safe Auto-Rules & background execution.");
        AddRuleText.Text = _loc.GetString("Import.AddRule", "Add Rule");
        PreviewBtnText.Text = _loc.GetString("Import.Preview", "Preview File");
        CommitBtnText.Text = _loc.GetString("Import.Commit", "Import Rows");
        CancelBtnText.Text = _loc.GetString("Common.Cancel", "Cancel");

        Step1Heading.Text = _loc.GetString("Import.Step1Heading", "1. CSV/Excel File & Column Mapping");
        TemplateCombo.Header = _loc.GetString("Import.TemplateLabel", "Import Template");
        SaveTemplateText.Text = _loc.GetString("Import.SaveTemplate", "Save Template");
        FilePathBox.Header = _loc.GetString("Import.FilePath", "CSV / Excel File Path");
        FilePathBox.PlaceholderText = @"C:\path\to\bank-statement.xlsx";
        EncodingCombo.Header = _loc.GetString("Import.EncodingLabel", "Encoding");
        DecimalSepCombo.Header = _loc.GetString("Import.DecimalLabel", "Number Format");
        DelimiterBox.Header = _loc.GetString("Import.Delimiter", "Delimiter");
        DateColBox.Header = _loc.GetString("Import.DateCol", "Date Col");
        DescColBox.Header = _loc.GetString("Import.DescCol", "Desc Col");
        AmtColBox.Header = _loc.GetString("Import.AmountCol", "Amount Col");
        SkipRowsBox.Header = _loc.GetString("Import.SkipRows", "Skip Rows");
        TargetAccountCombo.Header = _loc.GetString("Import.TargetAccount", "Target Bank/Wallet Account");
        OffsetAccountCombo.Header = _loc.GetString("Import.OffsetAccount", "Offset Expense/Income Account");
        Step3Heading.Text = _loc.GetString("Import.Step3Heading", "2. Preview & Deduplication");
        ColHeaderDate.Text = _loc.GetString("Import.ColDate", "DATE");
        ColHeaderDesc.Text = _loc.GetString("Import.ColDescription", "DESCRIPTION · CATEGORY");
        ColHeaderAmount.Text = _loc.GetString("Import.ColAmount", "AMOUNT");
        ColHeaderStatus.Text = _loc.GetString("Import.ColStatus", "STATUS");
        PreviewPaginationBar.UnitLabel = _loc.GetString("Import.PaginationUnit", "rows");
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
        picker.FileTypeFilter.Add(".xlsx");
        picker.FileTypeFilter.Add(".txt");

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.CurrentInstance);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            ViewModel.FilePath = file.Path;
        }
    }

    private void OnEncodingSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EncodingCombo.SelectedItem is ComboBoxItem { Tag: string enc })
        {
            ViewModel.EncodingName = enc;
        }
    }

    private void OnDecimalSepSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DecimalSepCombo.SelectedItem is ComboBoxItem { Tag: string sep })
        {
            ViewModel.DecimalSeparator = sep;
        }
    }

    private void OnTemplateSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = TemplateCombo.SelectedItem as ImportTemplateRecord;
        DeleteTemplateButton.IsEnabled = selected is not null;
        if (selected is null)
        {
            return;
        }

        ViewModel.ApplyTemplate(selected);
        SyncColumnInputsFromViewModel();
        EncodingCombo.SelectedIndex = string.Equals(selected.Encoding, "windows-1258", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        DecimalSepCombo.SelectedIndex = selected.DecimalSeparator == "," ? 1 : 0;
    }

    private async void OnSaveTemplateClick(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Header = _loc.GetString("Import.TemplateName", "Template Name"),
            PlaceholderText = "Vietcombank / Techcombank..."
        };
        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Import.SaveTemplate", "Save Template"),
            Content = nameBox,
            PrimaryButtonText = _loc.GetString("Common.Save", "Save"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg);
        nameBox.TextChanged += (_, _) => dlg.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.SaveTemplateAsync(nameBox.Text.Trim());
        }
    }

    private async void OnDeleteTemplateClick(object sender, RoutedEventArgs e)
    {
        if (TemplateCombo.SelectedItem is ImportTemplateRecord tpl)
        {
            await ViewModel.DeleteTemplateAsync(tpl.Id);
            TemplateCombo.SelectedItem = null;
        }
    }

    private async void OnCommitImportClick(object sender, RoutedEventArgs e)
    {
        if (TargetAccountCombo.SelectedItem is not AccountSummary target || OffsetAccountCombo.SelectedItem is not AccountSummary offset)
        {
            ViewModel.ErrorCode = "VALIDATION_REQUIRED";
            ViewModel.ErrorMessage = _loc.GetString("Import.Error.SelectAccounts", "Vui lòng chọn đầy đủ Tài khoản đích và Tài khoản đối ứng.");
            ViewModel.HasError = true;
            return;
        }

        if (string.Equals(target.Account.Id, offset.Account.Id, StringComparison.Ordinal))
        {
            ViewModel.ErrorCode = "VALIDATION_REQUIRED";
            ViewModel.ErrorMessage = _loc.GetString("Import.Error.SameAccounts", "Tài khoản đích và Tài khoản đối ứng không được trùng nhau.");
            ViewModel.HasError = true;
            return;
        }

        await ViewModel.CommitAsync(target.Account.Id, offset.Account.Id);
    }

    private async void OnAddAutoRuleClick(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Header = _loc.GetString("Import.RuleDialog.Name", "Tên quy tắc"),
            PlaceholderText = "Grab / Coffee"
        };
        var patternBox = new TextBox
        {
            Header = _loc.GetString("Import.RuleDialog.Pattern", "Mẫu khớp"),
            PlaceholderText = "GRAB|HIGHLANDS"
        };
        var opCombo = new ComboBox
        {
            Header = _loc.GetString("Import.RuleDialog.Operator", "Toán tử"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        opCombo.Items.Add(MatchOperator.Contains);
        opCombo.Items.Add(MatchOperator.Equals);
        opCombo.Items.Add(MatchOperator.Regex);
        opCombo.SelectedIndex = 0;

        var catCombo = new ComboBox
        {
            Header = _loc.GetString("Import.RuleDialog.TargetCategory", "Danh mục đích"),
            ItemsSource = ViewModel.Categories,
            DisplayMemberPath = "Name",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (ViewModel.Categories.Count > 0) catCombo.SelectedIndex = 0;

        var panel = new StackPanel { Spacing = 8, MinWidth = 520, MaxWidth = 600 };
        panel.Children.Add(DialogService.CreateTwoColumnRow(nameBox, opCombo));
        panel.Children.Add(DialogService.CreateTwoColumnRow(patternBox, catCombo));

        var dlg = new ContentDialog
        {
            Title = _loc.GetString("Import.AddRule", "Add Auto-Rule"),
            Content = DialogService.WrapInAdaptiveScroll(panel, XamlRoot),
            PrimaryButtonText = _loc.GetString("Common.Save", "Save"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dlg, DialogSize.Medium);

        void ValidateRule()
        {
            dlg.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text)
                && !string.IsNullOrWhiteSpace(patternBox.Text)
                && catCombo.SelectedItem is LedgerVault.Domain.Entities.Category;
        }
        nameBox.TextChanged += (_, _) => ValidateRule();
        patternBox.TextChanged += (_, _) => ValidateRule();
        catCombo.SelectionChanged += (_, _) => ValidateRule();

        if (await dlg.ShowAsync() == ContentDialogResult.Primary
            && catCombo.SelectedItem is LedgerVault.Domain.Entities.Category cat)
        {
            var vaultId = string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;
            await ViewModel.SaveRuleAsync(new SaveAutoRuleRequest(
                vaultId, null, nameBox.Text.Trim(), 10, MatchField.Description,
                (MatchOperator)opCombo.SelectedItem, patternBox.Text.Trim(), cat.Id, true));
        }
    }

    private async void OnDeleteRuleClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            await ViewModel.DeleteRuleAsync(id);
        }
    }

    private void OnPreviewPageChanged(object? sender, int page) => ViewModel.SetPreviewPage(page);

    private void OnPreviewPageSizeChanged(object? sender, int pageSize) => ViewModel.SetPreviewPageSize(pageSize);
}
