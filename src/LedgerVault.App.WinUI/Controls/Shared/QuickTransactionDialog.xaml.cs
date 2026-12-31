using System.Globalization;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Controls.Shared;

public enum QuickTransactionMode
{
    Expense,
    Income,
    Transfer
}

/// <summary>
/// Unified modal dialog for creating Expense, Income, or Internal Transfer journal entries.
/// Triggerable globally from TitleBar (+), Ctrl+N, Dashboard, Transactions, and Debts.
/// </summary>
public sealed partial class QuickTransactionDialog : ContentDialog
{
    private readonly ILedgerService _ledgerService;
    private readonly IAccountService _accountService;
    private readonly ICategoryService _categoryService;
    private readonly IVaultService _vaultService;
    private readonly IFxRateService _fxRateService;
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly LocalizationService _loc;
    private readonly ToastNotificationService _toast;

    private QuickTransactionMode _mode = QuickTransactionMode.Expense;
    private List<AccountSummary> _allAccounts = [];
    private List<AccountSummary> _walletAccounts = [];
    private List<Category> _categories = [];
    private string? _preselectedAccountId;
    private string? _editingEntryId;
    private int _editingEntryVersion;
    private bool _isEditMode;
    private bool _isStructuredDebtSplitEdit;
    private decimal? _preservedEditFxRate;
    private bool _hasSavedAny;
    private bool _suppressAccountSwap;
    private string _vaultBaseCurrency = "VND";
    private readonly List<SplitRowControl> _splitRows = [];
    private List<string> _recentDescriptions = [];

    private sealed record SplitRowControl(Grid Root, ComboBox CategoryCombo, Controls.UI.CurrencyInput AmountInput);

    public bool HasSavedAny => _hasSavedAny;

    public static QuickTransactionDialog ForEdit(ViewModels.TransactionListItem entry)
    {
        var dlg = new QuickTransactionDialog(
            entry.EntryType == EntryType.Transfer ? QuickTransactionMode.Transfer : QuickTransactionMode.Expense,
            prefillAmountMinor: entry.TotalDebitMinor,
            prefillDescription: entry.Description);
        dlg._isEditMode = true;
        dlg._editingEntryId = entry.Id;
        dlg._editingEntryVersion = entry.Version;
        if (DateOnly.TryParseExact(entry.EntryDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            dlg.EntryDatePicker.Date = dt;
        }
        if (!string.IsNullOrWhiteSpace(entry.Notes))
        {
            dlg.NotesBox.Text = entry.Notes;
        }
        dlg.AddAnotherCheckBox.Visibility = Visibility.Collapsed;
        return dlg;
    }

    public QuickTransactionDialog(
        QuickTransactionMode initialMode = QuickTransactionMode.Expense,
        string? preselectedAccountId = null,
        long? prefillAmountMinor = null,
        string? prefillDescription = null)
    {
        _ledgerService = App.Services.GetRequiredService<ILedgerService>();
        _accountService = App.Services.GetRequiredService<IAccountService>();
        _categoryService = App.Services.GetRequiredService<ICategoryService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        _fxRateService = App.Services.GetRequiredService<IFxRateService>();
        _bootstrapper = App.Services.GetRequiredService<IDatabaseBootstrapper>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _toast = App.Services.GetRequiredService<ToastNotificationService>();

        _mode = initialMode;
        _preselectedAccountId = preselectedAccountId;

        InitializeComponent();
        ApplyLocalizedText();
        EntryDatePicker.Date = DateOnly.FromDateTime(DateTime.Now);

        if (!string.IsNullOrWhiteSpace(prefillDescription))
        {
            DescriptionBox.Text = prefillDescription;
        }

        if (prefillAmountMinor is > 0)
        {
            AmountInput.SetMinorValue(prefillAmountMinor.Value);
        }

        Loaded += OnLoaded;
        PrimaryButtonClick += OnPrimaryButtonClick;
    }

    private string ActiveVaultId =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        DialogService.ApplyObsidianDialogStyle(this, DialogSize.Medium);
        if (XamlRoot is { Size.Height: > 0 } root)
        {
            DialogScroll.MaxHeight = Math.Max(340, root.Size.Height - 190);
        }
        DestAmountInput.AmountMinorChanged += (_, _) => UpdateFxRatePreview();
        AmountInput.AmountMinorChanged += (_, _) =>
        {
            UpdateFxRatePreview();
            UpdateSplitRemaining();
        };

        await LoadDataAsync();
        var recentRes = await _ledgerService.ListJournalEntriesAsync(ActiveVaultId, limit: 50);
        if (recentRes.IsSuccess && recentRes.Value is not null)
        {
            _recentDescriptions = recentRes.Value
                .Select(e => e.Entry.Description?.Trim() ?? string.Empty)
                .Where(d => d.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(30)
                .ToList();
        }
        if (_isEditMode && !string.IsNullOrEmpty(_editingEntryId))
        {
            Title = _loc.GetString("Transactions.EditTitle", "Sửa bút toán");
            await LoadExistingEntryForEditAsync(_editingEntryId);
        }
        else
        {
            SetMode(_mode);
            AmountInput.Focus(FocusState.Programmatic);
        }
    }

    private async Task LoadExistingEntryForEditAsync(string entryId)
    {
        var linesRes = await _ledgerService.GetEntryLinesAsync(ActiveVaultId, entryId);
        if (!linesRes.IsSuccess || linesRes.Value is null || linesRes.Value.Count == 0)
        {
            SetMode(_mode);
            return;
        }

        var lines = linesRes.Value;
        var debitLines = lines.Where(l => l.Direction == LineDirection.Debit).ToList();
        var creditLines = lines.Where(l => l.Direction == LineDirection.Credit).ToList();
        var accountMap = _allAccounts.ToDictionary(a => a.Account.Id, a => a.Account, StringComparer.Ordinal);

        // Preserve original historical FX rate if editing a non-base-currency entry
        var foreignLine = lines.FirstOrDefault(l =>
            !string.Equals(l.Currency, _vaultBaseCurrency, StringComparison.OrdinalIgnoreCase));
        if (foreignLine is not null
            && LedgerVault.Domain.Primitives.CurrencyConverter.TryParsePositiveRate(foreignLine.ExchangeRateSnapshot, out var histRate)
            && LedgerVault.Domain.Primitives.CurrencyConverter.IsBaseAmountConsistent(
                foreignLine.AmountMinor, foreignLine.Currency, foreignLine.BaseAmountMinor, _vaultBaseCurrency, histRate, toleranceMinor: 2))
        {
            _preservedEditFxRate = histRate;
        }
        else if (foreignLine is not null && foreignLine.AmountMinor > 0 && foreignLine.BaseAmountMinor > 0)
        {
            _preservedEditFxRate = LedgerVault.Domain.Primitives.CurrencyConverter.ComputeMajorRate(
                foreignLine.AmountMinor, foreignLine.Currency, foreignLine.BaseAmountMinor, _vaultBaseCurrency);
        }

        // P0-06: Detect structured Debt Payment SPLIT (DEBIT Liability + DEBIT Expense / CREDIT Asset).
        // Preserve lines verbatim so editing metadata cannot corrupt Principal into Expense.
        var hasLiabilityDebit = debitLines.Any(l => accountMap.TryGetValue(l.AccountId, out var a) && a.Type == AccountType.Liability);
        var hasExpenseDebit = debitLines.Any(l => accountMap.TryGetValue(l.AccountId, out var a) && a.Type == AccountType.Expense);
        if (hasLiabilityDebit && hasExpenseDebit)
        {
            _isStructuredDebtSplitEdit = true;
            SetMode(QuickTransactionMode.Transfer);
            var payLine = creditLines.FirstOrDefault();
            var debtLine = debitLines.FirstOrDefault(l => accountMap.TryGetValue(l.AccountId, out var a) && a.Type == AccountType.Liability);
            if (payLine is not null)
            {
                SelectAccount(PrimaryAccountCombo, payLine.AccountId);
                AmountInput.CurrencyCode = payLine.Currency;
                AmountInput.SetMinorValue(payLine.AmountMinor);
            }
            if (debtLine is not null)
            {
                SelectAccount(DestinationAccountCombo, debtLine.AccountId);
            }
            PrimaryAccountCombo.IsEnabled = false;
            DestinationAccountCombo.IsEnabled = false;
            AmountInput.IsEnabled = false;
            SplitModeCheckBox.IsEnabled = false;
            return;
        }

        var isExpense = hasExpenseDebit;
        var isIncome = creditLines.Any(l => accountMap.TryGetValue(l.AccountId, out var a) && a.Type == AccountType.Income);

        if (isExpense)
        {
            SetMode(QuickTransactionMode.Expense);
            var payLine = creditLines.FirstOrDefault();
            if (payLine is not null)
            {
                SelectAccount(PrimaryAccountCombo, payLine.AccountId);
                AmountInput.CurrencyCode = payLine.Currency;
                AmountInput.SetMinorValue(payLine.AmountMinor);
            }

            if (debitLines.Count > 1)
            {
                SplitModeCheckBox.IsChecked = true;
                ClearSplitRows();
                foreach (var dl in debitLines)
                {
                    AddSplitRow(dl.CategoryId, dl.AmountMinor);
                }
                UpdateSplitRemaining();
            }
            else if (debitLines.Count == 1)
            {
                PopulateCategories(debitLines[0].CategoryId);
            }
        }
        else if (isIncome)
        {
            SetMode(QuickTransactionMode.Income);
            var recLine = debitLines.FirstOrDefault();
            if (recLine is not null)
            {
                SelectAccount(PrimaryAccountCombo, recLine.AccountId);
                AmountInput.CurrencyCode = recLine.Currency;
                AmountInput.SetMinorValue(recLine.AmountMinor);
            }

            if (creditLines.Count > 1)
            {
                SplitModeCheckBox.IsChecked = true;
                ClearSplitRows();
                foreach (var cl in creditLines)
                {
                    AddSplitRow(cl.CategoryId, cl.AmountMinor);
                }
                UpdateSplitRemaining();
            }
            else if (creditLines.Count == 1)
            {
                PopulateCategories(creditLines[0].CategoryId);
            }
        }
        else
        {
            SetMode(QuickTransactionMode.Transfer);
            var fromLine = creditLines.FirstOrDefault();
            var toLine = debitLines.FirstOrDefault();
            if (fromLine is not null)
            {
                SelectAccount(PrimaryAccountCombo, fromLine.AccountId);
                AmountInput.CurrencyCode = fromLine.Currency;
                AmountInput.SetMinorValue(fromLine.AmountMinor);
            }
            if (toLine is not null)
            {
                SelectAccount(DestinationAccountCombo, toLine.AccountId);
                DestAmountInput.CurrencyCode = toLine.Currency;
                DestAmountInput.SetMinorValue(toLine.AmountMinor);
            }
            UpdateFxTransferVisibility();
        }
    }

    private static void SelectAccount(ComboBox combo, string accountId)
    {
        if (combo.ItemsSource is IEnumerable<AccountOption> opts)
        {
            var match = opts.FirstOrDefault(o => string.Equals(o.Value.Account.Id, accountId, StringComparison.Ordinal));
            if (match is not null)
            {
                combo.SelectedItem = match;
            }
        }
    }

    private void ApplyLocalizedText()
    {
        Title = _loc.GetString("QuickTx.Title", "Thêm giao dịch mới");
        PrimaryButtonText = _loc.GetString("Common.Save", "Lưu");
        CloseButtonText = _loc.GetString("Common.Cancel", "Hủy");

        ExpenseTabText.Text = _loc.GetString("QuickTx.Expense", "Chi tiêu");
        IncomeTabText.Text = _loc.GetString("QuickTx.Income", "Thu nhập");
        TransferTabText.Text = _loc.GetString("QuickTx.Transfer", "Chuyển khoản");

        AmountInput.Header = _loc.GetString("Transactions.AmountLabel", "Số tiền");
        DestAmountInput.Header = _loc.GetString("QuickTx.DestAmount", "Số tiền thực nhận (ví đích)");
        EntryDatePicker.Header = _loc.GetString("QuickTx.Date", "Ngày giao dịch");
        CategoryCombo.Header = _loc.GetString("QuickTx.Category", "Danh mục");
        SplitModeCheckBox.Content = _loc.GetString("QuickTx.SplitMode", "Chia nhiều danh mục (Split)");
        AddSplitRowText.Text = _loc.GetString("QuickTx.AddSplitLine", "Thêm dòng chia");
        RefundCheckBox.Content = _loc.GetString("QuickTx.RefundCheck", "Hoàn tiền (ghi giảm chi tiêu thay vì tăng thu nhập)");
        TransferFeeInput.Header = _loc.GetString("QuickTx.TransferFeeHeader", "Phí chuyển khoản (tuỳ chọn)");
        NewCategoryNameBox.PlaceholderText = _loc.GetString("QuickTx.NewCategoryPlaceholder", "Tên danh mục mới...");
        CreateQuickCatBtnText.Text = _loc.GetString("Common.Add", "Thêm");
        DescriptionBox.Header = _loc.GetString("Transactions.DescriptionLabel", "Mô tả");
        DescriptionBox.PlaceholderText = _loc.GetString("QuickTx.DescriptionPlaceholder", "Ví dụ: Ăn trưa, Lương tháng...");
        NotesBox.Header = _loc.GetString("QuickTx.Notes", "Ghi chú (tùy chọn)");
        AddAnotherCheckBox.Content = _loc.GetString("QuickTx.SaveAndAddAnother", "Lưu & thêm giao dịch tiếp");

        NeedTwoWalletsStrip.Message = _loc.GetString("QuickTx.NeedTwoWallets", "Cần ít nhất 2 tài khoản/ví để chuyển khoản nội bộ.");
        QuickCreateWalletToggleText.Text = _loc.GetString("QuickTx.CreateWalletBtn", "Tạo ví mới nhanh");
        NewWalletNameBox.PlaceholderText = _loc.GetString("QuickTx.NewWalletPlaceholder", "Tên ví mới (VD: Techcombank)...");
        CreateQuickWalletBtnText.Text = _loc.GetString("Common.Add", "Thêm");
        NewWalletCurrencyCombo.Items.Clear();
        NewWalletCurrencyCombo.Items.Add("VND");
        NewWalletCurrencyCombo.Items.Add("USD");
        NewWalletCurrencyCombo.SelectedIndex = 0;

        NewWalletSubTypeCombo.ItemsSource = new List<SubTypeOption>
        {
            new(AccountSubType.Cash, _loc.GetString("Accounts.SubType.Cash", "Tiền mặt")),
            new(AccountSubType.Bank, _loc.GetString("Accounts.SubType.Bank", "Ngân hàng")),
            new(AccountSubType.CreditCard, _loc.GetString("Accounts.SubType.CreditCard", "Thẻ tín dụng")),
            new(AccountSubType.Savings, _loc.GetString("Accounts.SubType.Savings", "Tiết kiệm")),
            new(AccountSubType.Investment, _loc.GetString("Accounts.SubType.Investment", "Đầu tư")),
            new(AccountSubType.Gold, _loc.GetString("Accounts.SubType.Gold", "Vàng")),
            new(AccountSubType.Loan, _loc.GetString("Accounts.SubType.Loan", "Khoản vay"))
        };
        NewWalletSubTypeCombo.SelectedIndex = 1;
        NewWalletOpeningInput.Header = _loc.GetString("Accounts.OpeningBalanceHeaderVnd", "Số dư đầu kỳ");
    }

    private sealed record SubTypeOption(AccountSubType Value, string Label)
    {
        public override string ToString() => Label;
    }

    private void OnNewWalletCurrencyChanged(object sender, SelectionChangedEventArgs e)
    {
        NewWalletOpeningInput.CurrencyCode = NewWalletCurrencyCombo.SelectedItem as string ?? "VND";
    }

    private async Task LoadDataAsync()
    {
        var vaultId = ActiveVaultId;
        await _bootstrapper.BootstrapAsync(vaultId);

        // Read actual vault base_currency (fixes P0-04 hardcoded "VND")
        var vaultsRes = await _vaultService.ListVaultsAsync();
        if (vaultsRes.IsSuccess && vaultsRes.Value is not null)
        {
            var activeVault = vaultsRes.Value.FirstOrDefault(v => string.Equals(v.Id, vaultId, StringComparison.OrdinalIgnoreCase));
            if (activeVault is not null && !string.IsNullOrWhiteSpace(activeVault.BaseCurrency))
            {
                _vaultBaseCurrency = activeVault.BaseCurrency.Trim().ToUpperInvariant();
            }
        }

        var accountsRes = await _accountService.ListAccountsAsync(vaultId, includeArchived: false);
        if (accountsRes.IsSuccess && accountsRes.Value is not null)
        {
            _allAccounts = accountsRes.Value.ToList();
            _walletAccounts = _allAccounts
                .Where(a => a.Account.Type is AccountType.Asset or AccountType.Liability)
                .ToList();
        }

        var catRes = await _categoryService.ListCategoriesAsync(vaultId);
        if (catRes.IsSuccess && catRes.Value is not null)
        {
            _categories = catRes.Value.ToList();
        }

        PopulateAccounts();
        PopulateCategories();
    }

    private void PopulateAccounts(string? selectDestinationId = null)
    {
        var options = _walletAccounts
            .Select(a => new AccountOption(a, $"{a.Account.Name} ({a.Account.Currency})"))
            .ToList();

        _suppressAccountSwap = true;
        try
        {
            PrimaryAccountCombo.ItemsSource = options;
            DestinationAccountCombo.ItemsSource = options;

            if (options.Count > 0)
            {
                var preIdx = !string.IsNullOrEmpty(_preselectedAccountId)
                    ? options.FindIndex(o => o.Value.Account.Id == _preselectedAccountId)
                    : 0;
                PrimaryAccountCombo.SelectedIndex = preIdx >= 0 ? preIdx : 0;

                if (options.Count > 1)
                {
                    var destIdx = !string.IsNullOrEmpty(selectDestinationId)
                        ? options.FindIndex(o => o.Value.Account.Id == selectDestinationId)
                        : -1;
                    if (destIdx < 0 || destIdx == PrimaryAccountCombo.SelectedIndex)
                    {
                        destIdx = PrimaryAccountCombo.SelectedIndex == 0 ? 1 : 0;
                    }
                    DestinationAccountCombo.SelectedIndex = destIdx;
                }
                else
                {
                    DestinationAccountCombo.SelectedIndex = -1;
                }
            }
        }
        finally
        {
            _suppressAccountSwap = false;
        }
    }

    private void PopulateCategories(string? selectId = null)
    {
        var targetKind = _mode == QuickTransactionMode.Income ? CategoryKind.Income : CategoryKind.Expense;
        var filtered = _categories
            .Where(c => c.Kind == targetKind)
            .Select(c => new CategoryOption(c, c.Name))
            .ToList();

        CategoryCombo.ItemsSource = filtered;
        if (filtered.Count > 0)
        {
            var idx = !string.IsNullOrEmpty(selectId)
                ? filtered.FindIndex(c => c.Value.Id == selectId)
                : 0;
            CategoryCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
    }

    private void OnDescriptionTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }

        var query = sender.Text?.Trim() ?? string.Empty;
        sender.ItemsSource = string.IsNullOrEmpty(query)
            ? _recentDescriptions.Take(8).ToList()
            : _recentDescriptions
                .Where(d => d.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Take(8)
                .ToList();
    }

    private void OnDescriptionSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string chosen)
        {
            sender.Text = chosen;
        }
    }

    private void OnModeTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag })
        {
            var next = tag switch
            {
                "income" => QuickTransactionMode.Income,
                "transfer" => QuickTransactionMode.Transfer,
                _ => QuickTransactionMode.Expense
            };
            SetMode(next);
        }
    }

    private void SetMode(QuickTransactionMode mode)
    {
        _mode = mode;
        ExpenseTab.IsChecked = mode == QuickTransactionMode.Expense;
        IncomeTab.IsChecked = mode == QuickTransactionMode.Income;
        TransferTab.IsChecked = mode == QuickTransactionMode.Transfer;

        StyleTab(ExpenseTab, mode == QuickTransactionMode.Expense, "Brush.Badge.ExpenseBg", "Brush.Status.Expense");
        StyleTab(IncomeTab, mode == QuickTransactionMode.Income, "Brush.Badge.IncomeBg", "Brush.Status.Income");
        StyleTab(TransferTab, mode == QuickTransactionMode.Transfer, "Brush.Badge.TransferBg", "Brush.Status.Transfer");

        var isTransfer = mode == QuickTransactionMode.Transfer;
        var hasEnoughWallets = _walletAccounts.Count >= 2;
        DestinationAccountCombo.Visibility = isTransfer && hasEnoughWallets ? Visibility.Visible : Visibility.Collapsed;
        TransferFeeInput.Visibility = isTransfer && hasEnoughWallets ? Visibility.Visible : Visibility.Collapsed;
        TransferNeedTwoWalletsPanel.Visibility = isTransfer && !hasEnoughWallets ? Visibility.Visible : Visibility.Collapsed;
        QuickWalletRow.Visibility = Visibility.Collapsed;
        CategorySection.Visibility = isTransfer ? Visibility.Collapsed : Visibility.Visible;
        RefundCheckBox.Visibility = mode == QuickTransactionMode.Expense ? Visibility.Visible : Visibility.Collapsed;
        if (mode != QuickTransactionMode.Expense)
        {
            RefundCheckBox.IsChecked = false;
        }
        QuickCategoryRow.Visibility = Visibility.Collapsed;
        IsPrimaryButtonEnabled = !isTransfer || hasEnoughWallets;
        if (PrimaryAccountCombo.SelectedItem is AccountOption curPrimary)
        {
            TransferFeeInput.CurrencyCode = curPrimary.Value.Account.Currency;
        }

        PrimaryAccountCombo.Header = mode switch
        {
            QuickTransactionMode.Transfer => _loc.GetString("Transactions.FromAccount", "Từ tài khoản"),
            QuickTransactionMode.Income => _loc.GetString("QuickTx.ReceiveAccount", "Nhận vào tài khoản"),
            _ => _loc.GetString("QuickTx.PayAccount", "Thanh toán từ tài khoản")
        };
        DestinationAccountCombo.Header = _loc.GetString("Transactions.ToAccount", "Đến tài khoản");

        if (!isTransfer)
        {
            PopulateCategories();
        }
        UpdateFxTransferVisibility();
        InlineErrorStrip.IsOpen = false;
    }

    private void OnSplitModeToggled(object sender, RoutedEventArgs e)
    {
        var isSplit = SplitModeCheckBox.IsChecked == true;
        SingleCategoryRow.Visibility = isSplit ? Visibility.Collapsed : Visibility.Visible;
        SplitLinesSection.Visibility = isSplit ? Visibility.Visible : Visibility.Collapsed;
        if (isSplit && _splitRows.Count == 0)
        {
            AmountInput.TryParseMinor(out var total);
            AddSplitRow(null, total > 0 ? total : 0);
            AddSplitRow(null, 0);
        }
        UpdateSplitRemaining();
    }

    private void OnAddSplitRowClick(object sender, RoutedEventArgs e)
    {
        AddSplitRow(null, 0);
        UpdateSplitRemaining();
    }

    private void ClearSplitRows()
    {
        _splitRows.Clear();
        SplitRowsPanel.Children.Clear();
    }

    private void AddSplitRow(string? selectCategoryId, long amountMinor)
    {
        var rowGrid = new Grid { ColumnSpacing = 6 };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var targetKind = _mode == QuickTransactionMode.Income ? CategoryKind.Income : CategoryKind.Expense;
        var catOpts = _categories
            .Where(c => c.Kind == targetKind)
            .Select(c => new CategoryOption(c, c.Name))
            .ToList();

        var catCombo = new ComboBox
        {
            ItemsSource = catOpts,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Style = Microsoft.UI.Xaml.Application.Current.Resources["LedgerComboBoxStyle"] as Style
        };
        if (catOpts.Count > 0)
        {
            var idx = !string.IsNullOrEmpty(selectCategoryId)
                ? catOpts.FindIndex(c => c.Value.Id == selectCategoryId)
                : 0;
            catCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        Grid.SetColumn(catCombo, 0);

        var amtInput = new Controls.UI.CurrencyInput
        {
            CurrencyCode = (PrimaryAccountCombo.SelectedItem as AccountOption)?.Value.Account.Currency ?? _vaultBaseCurrency
        };
        if (amountMinor > 0)
        {
            amtInput.SetMinorValue(amountMinor);
        }
        amtInput.AmountMinorChanged += (_, _) => UpdateSplitRemaining();
        Grid.SetColumn(amtInput, 1);

        var removeBtn = new Button
        {
            Style = Microsoft.UI.Xaml.Application.Current.Resources["LedgerButtonStyle"] as Style,
            MinHeight = 32,
            Padding = new Thickness(8, 0, 8, 0),
            Content = new FontIcon { Glyph = "\uE74D", FontSize = 11 }
        };
        Grid.SetColumn(removeBtn, 2);

        rowGrid.Children.Add(catCombo);
        rowGrid.Children.Add(amtInput);
        rowGrid.Children.Add(removeBtn);

        var row = new SplitRowControl(rowGrid, catCombo, amtInput);
        removeBtn.Click += (_, _) =>
        {
            if (_splitRows.Count <= 2) return;
            _splitRows.Remove(row);
            SplitRowsPanel.Children.Remove(rowGrid);
            UpdateSplitRemaining();
        };

        _splitRows.Add(row);
        SplitRowsPanel.Children.Add(rowGrid);
    }

    private void UpdateSplitRemaining()
    {
        if (SplitModeCheckBox.IsChecked != true) return;
        AmountInput.TryParseMinor(out var total);
        long allocated = 0;
        foreach (var r in _splitRows)
        {
            if (r.AmountInput.TryParseMinor(out var m) && m > 0) allocated += m;
        }
        var remaining = total - allocated;
        var cur = (PrimaryAccountCombo.SelectedItem as AccountOption)?.Value.Account.Currency ?? _vaultBaseCurrency;
        var formatted = LocaleFormatter.FormatMoney(Math.Abs(remaining), cur, _loc.CurrentLanguage);
        SplitRemainingText.Text = remaining == 0
            ? _loc.GetString("QuickTx.SplitBalanced", "Đã khớp 100%")
            : remaining > 0
                ? _loc.Format("QuickTx.SplitRemaining", "Còn lại: {0}", formatted)
                : _loc.Format("QuickTx.SplitOver", "Vượt: {0}", formatted);
    }

    private void UpdateFxTransferVisibility()
    {
        if (_mode != QuickTransactionMode.Transfer
            || PrimaryAccountCombo.SelectedItem is not AccountOption fromOpt
            || DestinationAccountCombo.SelectedItem is not AccountOption destOpt)
        {
            FxTransferPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var isCross = !string.Equals(fromOpt.Value.Account.Currency, destOpt.Value.Account.Currency, StringComparison.OrdinalIgnoreCase);
        FxTransferPanel.Visibility = isCross ? Visibility.Visible : Visibility.Collapsed;
        if (isCross)
        {
            DestAmountInput.CurrencyCode = destOpt.Value.Account.Currency;
            UpdateFxRatePreview();
        }
    }

    private void UpdateFxRatePreview()
    {
        if (FxTransferPanel.Visibility != Visibility.Visible
            || PrimaryAccountCombo.SelectedItem is not AccountOption fromOpt
            || DestinationAccountCombo.SelectedItem is not AccountOption destOpt)
        {
            return;
        }

        if (!AmountInput.TryParseMinor(out var fromMinor) || fromMinor <= 0
            || !DestAmountInput.TryParseMinor(out var toMinor) || toMinor <= 0)
        {
            FxRatePreviewText.Text = _loc.GetString("QuickTx.FxHint", "Nhập số tiền thực nhận ở ví đích để tính tỷ giá tự động.");
            return;
        }

        var fromMajor = string.Equals(fromOpt.Value.Account.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? fromMinor / 100m : fromMinor;
        var toMajor = string.Equals(destOpt.Value.Account.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? toMinor / 100m : toMinor;
        var rate = fromMajor > 0 ? Math.Round(toMajor / fromMajor, 6, MidpointRounding.AwayFromZero) : 0m;
        FxRatePreviewText.Text = $"1 {fromOpt.Value.Account.Currency} ≈ {rate:0.######} {destOpt.Value.Account.Currency}";
    }

    private void StyleTab(ToggleButton btn, bool active, string activeBgKey, string activeFgKey)
    {
        var theme = ActualTheme;
        if (active)
        {
            if (ThemeService.ResolveBrush(activeBgKey, theme) is Brush bg) btn.Background = bg;
            if (ThemeService.ResolveBrush(activeFgKey, theme) is Brush fg) btn.Foreground = fg;
        }
        else
        {
            if (ThemeService.ResolveBrush("Brush.Surface.L1", theme) is Brush bg) btn.Background = bg;
            if (ThemeService.ResolveBrush("Brush.Text.Secondary", theme) is Brush fg) btn.Foreground = fg;
        }
    }

    private void OnPrimaryAccountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PrimaryAccountCombo.SelectedItem is AccountOption opt)
        {
            AmountInput.CurrencyCode = opt.Value.Account.Currency;
        }

        if (_suppressAccountSwap || _mode != QuickTransactionMode.Transfer || _walletAccounts.Count < 2)
        {
            UpdateFxTransferVisibility();
            return;
        }

        if (PrimaryAccountCombo.SelectedIndex >= 0 && PrimaryAccountCombo.SelectedIndex == DestinationAccountCombo.SelectedIndex)
        {
            _suppressAccountSwap = true;
            try
            {
                DestinationAccountCombo.SelectedIndex = PrimaryAccountCombo.SelectedIndex == 0 ? 1 : 0;
            }
            finally
            {
                _suppressAccountSwap = false;
            }
        }
        UpdateFxTransferVisibility();
    }

    private void OnDestinationAccountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAccountSwap || _mode != QuickTransactionMode.Transfer || _walletAccounts.Count < 2)
        {
            UpdateFxTransferVisibility();
            return;
        }

        if (DestinationAccountCombo.SelectedIndex >= 0 && DestinationAccountCombo.SelectedIndex == PrimaryAccountCombo.SelectedIndex)
        {
            _suppressAccountSwap = true;
            try
            {
                PrimaryAccountCombo.SelectedIndex = DestinationAccountCombo.SelectedIndex == 0 ? 1 : 0;
            }
            finally
            {
                _suppressAccountSwap = false;
            }
        }
    }

    private void OnToggleQuickWalletClick(object sender, RoutedEventArgs e)
    {
        QuickWalletRow.Visibility = QuickWalletRow.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (QuickWalletRow.Visibility == Visibility.Visible)
        {
            NewWalletNameBox.Focus(FocusState.Programmatic);
        }
    }

    private async void OnCreateQuickWalletClick(object sender, RoutedEventArgs e)
    {
        var name = NewWalletNameBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var currency = NewWalletCurrencyCombo.SelectedItem as string
            ?? (PrimaryAccountCombo.SelectedItem as AccountOption)?.Value.Account.Currency
            ?? "VND";
        var subType = (NewWalletSubTypeCombo.SelectedItem as SubTypeOption)?.Value ?? AccountSubType.Bank;
        var isLiability = subType is AccountSubType.CreditCard or AccountSubType.Loan;
        var accountType = isLiability ? AccountType.Liability : AccountType.Asset;
        var isLiquid = subType is AccountSubType.Cash or AccountSubType.Bank;
        NewWalletOpeningInput.TryParseMinor(out var openingMinor);

        var createRes = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            VaultId: ActiveVaultId,
            Name: name,
            Type: accountType,
            SubType: subType,
            Currency: currency,
            IsLiquid: isLiquid,
            OpeningBalanceMinor: Math.Max(0L, openingMinor)));

        if (createRes.IsSuccess && createRes.Value is not null)
        {
            _allAccounts.Add(createRes.Value);
            _walletAccounts.Add(createRes.Value);
            NewWalletNameBox.Text = string.Empty;
            NewWalletOpeningInput.Text = string.Empty;
            QuickWalletRow.Visibility = Visibility.Collapsed;
            PopulateAccounts(selectDestinationId: createRes.Value.Account.Id);
            SetMode(QuickTransactionMode.Transfer);
        }
        else if (createRes.Error is { } err)
        {
            ShowError(_loc.GetErrorMessage(err));
        }
    }

    private void OnToggleQuickCategoryClick(object sender, RoutedEventArgs e)
    {
        QuickCategoryRow.Visibility = QuickCategoryRow.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (QuickCategoryRow.Visibility == Visibility.Visible)
        {
            NewCategoryNameBox.Focus(FocusState.Programmatic);
        }
    }

    private bool _isCreatingQuickEntity;

    private async void OnCreateQuickCategoryClick(object sender, RoutedEventArgs e)
    {
        if (_isCreatingQuickEntity)
        {
            return;
        }

        var name = NewCategoryNameBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        _isCreatingQuickEntity = true;
        try
        {
            var kind = _mode == QuickTransactionMode.Income ? CategoryKind.Income : CategoryKind.Expense;
            var res = await _categoryService.CreateCategoryAsync(ActiveVaultId, name, kind);
            if (res.IsSuccess && res.Value is not null)
            {
                _categories.Add(res.Value);
                NewCategoryNameBox.Text = string.Empty;
                QuickCategoryRow.Visibility = Visibility.Collapsed;
                PopulateCategories(res.Value.Id);
            }
            else if (res.Error is { } err)
            {
                ShowError(_loc.GetErrorMessage(err));
            }
        }
        finally
        {
            _isCreatingQuickEntity = false;
        }
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        InlineErrorStrip.IsOpen = false;

        if (PrimaryAccountCombo.SelectedItem is not AccountOption primaryOpt)
        {
            args.Cancel = true;
            ShowError(_loc.GetString("QuickTx.NoAccountError", "Vui lòng tạo ít nhất 1 tài khoản/ví trước khi ghi giao dịch."));
            return;
        }

        if (!AmountInput.TryParseMinor(out var amountMinor) || amountMinor <= 0)
        {
            args.Cancel = true;
            ShowError(_loc.GetString("Error.Validation.InvalidAmount", "Số tiền không hợp lệ."));
            return;
        }

        var currency = primaryOpt.Value.Account.Currency;
        var entryDate = EntryDatePicker.IsoDate;
        var notes = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : NotesBox.Text.Trim();

        var deferral = args.GetDeferral();
        try
        {
            List<JournalLineInput> lines;
            EntryType entryType;
            string description;

            if (_mode == QuickTransactionMode.Transfer)
            {
                if (DestinationAccountCombo.SelectedItem is not AccountOption destOpt)
                {
                    args.Cancel = true;
                    ShowError(_loc.GetString("Error.Validation.Required", "Vui lòng chọn đầy đủ tài khoản."));
                    return;
                }

                if (primaryOpt.Value.Account.Id == destOpt.Value.Account.Id)
                {
                    args.Cancel = true;
                    ShowError(_loc.GetString("Transactions.SameAccountError", "Tài khoản nguồn và đích phải khác nhau."));
                    return;
                }

                var fromCur = currency;
                var toCur = destOpt.Value.Account.Currency;
                entryType = EntryType.Transfer;
                description = string.IsNullOrWhiteSpace(DescriptionBox.Text)
                    ? $"{primaryOpt.Value.Account.Name} → {destOpt.Value.Account.Name}"
                    : DescriptionBox.Text.Trim();

                if (!string.Equals(fromCur, toCur, StringComparison.OrdinalIgnoreCase))
                {
                    if (!DestAmountInput.TryParseMinor(out var destMinor) || destMinor <= 0)
                    {
                        args.Cancel = true;
                        ShowError(_loc.GetString("QuickTx.FxHint", "Nhập số tiền thực nhận ở ví đích để tính tỷ giá tự động."));
                        return;
                    }

                    // Canonical major-per-major FX rate convention (fixes P0-02 100x corruption)
                    long sharedBaseMinor;
                    string fromRateText;
                    string toRateText;

                    if (string.Equals(fromCur, _vaultBaseCurrency, StringComparison.OrdinalIgnoreCase))
                    {
                        sharedBaseMinor = amountMinor;
                        fromRateText = "1";
                        var toMajorRate = LedgerVault.Domain.Primitives.CurrencyConverter.ComputeMajorRate(
                            destMinor, toCur, sharedBaseMinor, _vaultBaseCurrency);
                        toRateText = LedgerVault.Domain.Primitives.CurrencyConverter.FormatRate(toMajorRate);
                    }
                    else if (string.Equals(toCur, _vaultBaseCurrency, StringComparison.OrdinalIgnoreCase))
                    {
                        sharedBaseMinor = destMinor;
                        toRateText = "1";
                        var fromMajorRate = LedgerVault.Domain.Primitives.CurrencyConverter.ComputeMajorRate(
                            amountMinor, fromCur, sharedBaseMinor, _vaultBaseCurrency);
                        fromRateText = LedgerVault.Domain.Primitives.CurrencyConverter.FormatRate(fromMajorRate);
                    }
                    else
                    {
                        var convRes = await _fxRateService.ConvertToBaseAsync(ActiveVaultId, amountMinor, fromCur, _preservedEditFxRate);
                        sharedBaseMinor = convRes.IsSuccess && convRes.Value is not null
                            ? convRes.Value.BaseAmountMinor
                            : amountMinor;
                        var fromMajorRate = LedgerVault.Domain.Primitives.CurrencyConverter.ComputeMajorRate(
                            amountMinor, fromCur, sharedBaseMinor, _vaultBaseCurrency);
                        var toMajorRate = LedgerVault.Domain.Primitives.CurrencyConverter.ComputeMajorRate(
                            destMinor, toCur, sharedBaseMinor, _vaultBaseCurrency);
                        fromRateText = LedgerVault.Domain.Primitives.CurrencyConverter.FormatRate(fromMajorRate);
                        toRateText = LedgerVault.Domain.Primitives.CurrencyConverter.FormatRate(toMajorRate);
                    }

                    lines =
                    [
                        new(destOpt.Value.Account.Id, null, LineDirection.Debit, destMinor, toCur, sharedBaseMinor, toRateText, description),
                        new(primaryOpt.Value.Account.Id, null, LineDirection.Credit, amountMinor, fromCur, sharedBaseMinor, fromRateText, description)
                    ];
                }
                else
                {
                    var fxConv = await ResolveBaseAmountAsync(amountMinor, currency);
                    lines =
                    [
                        new(destOpt.Value.Account.Id, null, LineDirection.Debit, amountMinor, currency, fxConv.BaseAmountMinor, fxConv.RateText, description),
                        new(primaryOpt.Value.Account.Id, null, LineDirection.Credit, amountMinor, currency, fxConv.BaseAmountMinor, fxConv.RateText, description)
                    ];
                }

                // Optional Transfer Fee: DR ExpenseOffset(fee) / CR FromAccount(fee) in same balanced entry
                if (!string.IsNullOrWhiteSpace(TransferFeeInput.Text)
                    && TransferFeeInput.TryParseMinor(out var feeMinor)
                    && feeMinor > 0)
                {
                    var feeOffset = await EnsureSystemOffsetAccountAsync(AccountType.Expense, fromCur);
                    if (feeOffset is null)
                    {
                        args.Cancel = true;
                        ShowError(_loc.GetString("Error.Internal.Unexpected", "Không thể tạo tài khoản đối ứng."));
                        return;
                    }

                    var feeFx = await ResolveBaseAmountAsync(feeMinor, fromCur);
                    var feeMemo = _loc.GetString("QuickTx.TransferFeeDesc", "Phí chuyển khoản");
                    lines.Add(new(feeOffset.Id, null, LineDirection.Debit, feeMinor, fromCur, feeFx.BaseAmountMinor, feeFx.RateText, feeMemo));
                    lines.Add(new(primaryOpt.Value.Account.Id, null, LineDirection.Credit, feeMinor, fromCur, feeFx.BaseAmountMinor, feeFx.RateText, feeMemo));
                }
            }
            else if (SplitModeCheckBox.IsChecked == true)
            {
                var targetType = _mode == QuickTransactionMode.Income ? AccountType.Income : AccountType.Expense;
                var offsetAccount = await EnsureSystemOffsetAccountAsync(targetType, currency);
                if (offsetAccount is null)
                {
                    args.Cancel = true;
                    ShowError(_loc.GetString("Error.Internal.Unexpected", "Không thể tạo tài khoản đối ứng."));
                    return;
                }

                long sumSplits = 0;
                var splitInputs = new List<(string? CatId, long Minor)>();
                foreach (var sr in _splitRows)
                {
                    if (!sr.AmountInput.TryParseMinor(out var sm) || sm <= 0)
                    {
                        args.Cancel = true;
                        ShowError(_loc.GetString("Error.Validation.InvalidAmount", "Số tiền không hợp lệ."));
                        return;
                    }
                    sumSplits += sm;
                    splitInputs.Add(((sr.CategoryCombo.SelectedItem as CategoryOption)?.Value.Id, sm));
                }

                if (sumSplits != amountMinor)
                {
                    args.Cancel = true;
                    ShowError(_loc.GetString("QuickTx.SplitUnbalancedError", "Tổng các dòng chia phải bằng đúng tổng số tiền giao dịch."));
                    return;
                }

                entryType = EntryType.Split;
                description = string.IsNullOrWhiteSpace(DescriptionBox.Text)
                    ? (_mode == QuickTransactionMode.Income
                        ? _loc.GetString("QuickTx.Income", "Thu nhập")
                        : _loc.GetString("QuickTx.Expense", "Chi tiêu"))
                    : DescriptionBox.Text.Trim();

                var fxTotal = await ResolveBaseAmountAsync(amountMinor, currency);
                var splitBaseAmounts = new List<long>(splitInputs.Count);
                long sumBaseSplits = 0;
                for (var i = 0; i < splitInputs.Count; i++)
                {
                    long sb;
                    if (i == splitInputs.Count - 1)
                    {
                        // Absorb any 1-unit rounding remainder on the last split line so Σ Debit == Σ Credit exactly
                        sb = Math.Max(1L, fxTotal.BaseAmountMinor - sumBaseSplits);
                    }
                    else
                    {
                        sb = LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(
                            splitInputs[i].Minor, currency, _vaultBaseCurrency, fxTotal.MajorRate);
                        sumBaseSplits += sb;
                    }
                    splitBaseAmounts.Add(sb);
                }

                lines = [];
                if (_mode == QuickTransactionMode.Expense)
                {
                    for (var i = 0; i < splitInputs.Count; i++)
                    {
                        lines.Add(new(offsetAccount.Id, splitInputs[i].CatId, LineDirection.Debit, splitInputs[i].Minor, currency, splitBaseAmounts[i], fxTotal.RateText, description));
                    }
                    lines.Add(new(primaryOpt.Value.Account.Id, null, LineDirection.Credit, amountMinor, currency, fxTotal.BaseAmountMinor, fxTotal.RateText, description));
                }
                else
                {
                    lines.Add(new(primaryOpt.Value.Account.Id, null, LineDirection.Debit, amountMinor, currency, fxTotal.BaseAmountMinor, fxTotal.RateText, description));
                    for (var i = 0; i < splitInputs.Count; i++)
                    {
                        lines.Add(new(offsetAccount.Id, splitInputs[i].CatId, LineDirection.Credit, splitInputs[i].Minor, currency, splitBaseAmounts[i], fxTotal.RateText, description));
                    }
                }
            }
            else
            {
                var catOpt = CategoryCombo.SelectedItem as CategoryOption;
                var targetType = _mode == QuickTransactionMode.Income ? AccountType.Income : AccountType.Expense;
                var offsetAccount = await EnsureSystemOffsetAccountAsync(targetType, currency);
                if (offsetAccount is null)
                {
                    args.Cancel = true;
                    ShowError(_loc.GetString("Error.Internal.Unexpected", "Không thể tạo tài khoản đối ứng."));
                    return;
                }

                entryType = EntryType.Standard;
                description = string.IsNullOrWhiteSpace(DescriptionBox.Text)
                    ? (catOpt?.Value.Name ?? (_mode == QuickTransactionMode.Income
                        ? _loc.GetString("QuickTx.Income", "Thu nhập")
                        : _loc.GetString("QuickTx.Expense", "Chi tiêu")))
                    : DescriptionBox.Text.Trim();

                var fxConv = await ResolveBaseAmountAsync(amountMinor, currency);
                var isRefund = _mode == QuickTransactionMode.Expense && RefundCheckBox.IsChecked == true;
                if (_mode == QuickTransactionMode.Expense && !isRefund)
                {
                    lines =
                    [
                        new(offsetAccount.Id, catOpt?.Value.Id, LineDirection.Debit, amountMinor, currency, fxConv.BaseAmountMinor, fxConv.RateText, description),
                        new(primaryOpt.Value.Account.Id, null, LineDirection.Credit, amountMinor, currency, fxConv.BaseAmountMinor, fxConv.RateText, description)
                    ];
                }
                else
                {
                    // Income (DR Asset / CR Income) OR Expense Refund (DR Asset / CR Expense)
                    lines =
                    [
                        new(primaryOpt.Value.Account.Id, null, LineDirection.Debit, amountMinor, currency, fxConv.BaseAmountMinor, fxConv.RateText, description),
                        new(offsetAccount.Id, catOpt?.Value.Id, LineDirection.Credit, amountMinor, currency, fxConv.BaseAmountMinor, fxConv.RateText, description)
                    ];
                }
            }

            if (_isEditMode && !string.IsNullOrEmpty(_editingEntryId))
            {
                var updateRes = await _ledgerService.UpdateJournalEntryAsync(new UpdateJournalEntryRequest(
                    VaultId: ActiveVaultId,
                    EntryId: _editingEntryId,
                    ExpectedVersion: _editingEntryVersion,
                    EntryDate: entryDate,
                    Description: description,
                    Notes: notes,
                    Lines: _isStructuredDebtSplitEdit ? null : lines));

                if (!updateRes.IsSuccess)
                {
                    args.Cancel = true;
                    ShowError(updateRes.Error is { } err
                        ? _loc.GetErrorMessage(err)
                        : _loc.GetString("Error.Internal.Unexpected", "Lỗi không xác định."));
                    return;
                }

                _hasSavedAny = true;
                var updMsg = $"{description} · {LocaleFormatter.FormatMoney(amountMinor, currency, _loc.CurrentLanguage)}";
                _toast.ShowSuccess(_loc.GetString("Transactions.UpdatedSuccess", "Đã cập nhật bút toán."), updMsg);
                return;
            }

            var postRes = await _ledgerService.PostJournalEntryAsync(new PostJournalEntryRequest(
                VaultId: ActiveVaultId,
                EntryDate: entryDate,
                Description: description,
                EntryType: entryType,
                Lines: lines,
                Notes: notes));

            if (!postRes.IsSuccess)
            {
                args.Cancel = true;
                ShowError(postRes.Error is { } err
                    ? _loc.GetErrorMessage(err)
                    : _loc.GetString("Error.Internal.Unexpected", "Lỗi không xác định."));
                return;
            }

            _hasSavedAny = true;

            var toastMsg = $"{description} · {LocaleFormatter.FormatMoney(amountMinor, currency, _loc.CurrentLanguage)}";
            _toast.ShowSuccess(_loc.GetString("Transactions.CreatedSuccess", "Đã ghi nhận giao dịch thành công."), toastMsg);

            if (AddAnotherCheckBox.IsChecked == true)
            {
                args.Cancel = true;
                AmountInput.Text = string.Empty;
                DescriptionBox.Text = string.Empty;
                NotesBox.Text = string.Empty;
                InlineErrorStrip.IsOpen = false;
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async Task<FxConversionResult> ResolveBaseAmountAsync(long amountMinor, string currency)
    {
        if (string.Equals(currency, _vaultBaseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return new FxConversionResult(amountMinor, 1m, "1", _vaultBaseCurrency);
        }

        var res = await _fxRateService.ConvertToBaseAsync(ActiveVaultId, amountMinor, currency, _preservedEditFxRate);
        if (res.IsSuccess && res.Value is not null)
        {
            return res.Value;
        }

        var fallbackRate = _preservedEditFxRate ?? LedgerVault.Domain.Primitives.CurrencyConverter.GetDefaultMajorRate(currency, _vaultBaseCurrency);
        var fallbackBase = LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(amountMinor, currency, _vaultBaseCurrency, fallbackRate);
        return new FxConversionResult(
            fallbackBase,
            fallbackRate,
            LedgerVault.Domain.Primitives.CurrencyConverter.FormatRate(fallbackRate),
            _vaultBaseCurrency);
    }

    private async Task<Account?> EnsureSystemOffsetAccountAsync(AccountType type, string currency)
    {
        var existing = _allAccounts.FirstOrDefault(a =>
            a.Account.Type == type &&
            string.Equals(a.Account.Currency, currency, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing.Account;
        }

        var name = type == AccountType.Income ? $"Thu nhập ({currency})" : $"Chi tiêu ({currency})";
        var createRes = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            VaultId: ActiveVaultId,
            Name: name,
            Type: type,
            SubType: AccountSubType.Cash,
            Currency: currency,
            IsLiquid: false,
            OpeningBalanceMinor: 0));

        if (createRes.IsSuccess && createRes.Value is not null)
        {
            _allAccounts.Add(createRes.Value);
            return createRes.Value.Account;
        }

        return null;
    }

    private void ShowError(string message)
    {
        InlineErrorStrip.Severity = NoticeSeverity.Error;
        InlineErrorStrip.Message = message;
        InlineErrorStrip.IsOpen = true;
    }

    private sealed record AccountOption(AccountSummary Value, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record CategoryOption(Category Value, string Label)
    {
        public override string ToString() => Label;
    }
}
