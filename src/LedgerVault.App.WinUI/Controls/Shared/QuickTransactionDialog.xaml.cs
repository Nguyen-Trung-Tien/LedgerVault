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
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly LocalizationService _loc;
    private readonly ToastNotificationService _toast;

    private QuickTransactionMode _mode = QuickTransactionMode.Expense;
    private List<AccountSummary> _allAccounts = [];
    private List<AccountSummary> _walletAccounts = [];
    private List<Category> _categories = [];
    private string? _preselectedAccountId;
    private bool _hasSavedAny;
    private bool _suppressAccountSwap;

    public bool HasSavedAny => _hasSavedAny;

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
        _bootstrapper = App.Services.GetRequiredService<IDatabaseBootstrapper>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _toast = App.Services.GetRequiredService<ToastNotificationService>();

        _mode = initialMode;
        _preselectedAccountId = preselectedAccountId;

        InitializeComponent();
        ApplyLocalizedText();
        EntryDatePicker.Date = DateTimeOffset.Now;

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
        DialogService.ApplyObsidianDialogStyle(this);
        await LoadDataAsync();
        SetMode(_mode);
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
        EntryDatePicker.Header = _loc.GetString("QuickTx.Date", "Ngày giao dịch");
        CategoryCombo.Header = _loc.GetString("QuickTx.Category", "Danh mục");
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
    }

    private async Task LoadDataAsync()
    {
        var vaultId = ActiveVaultId;
        await _bootstrapper.BootstrapAsync(vaultId);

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
        TransferNeedTwoWalletsPanel.Visibility = isTransfer && !hasEnoughWallets ? Visibility.Visible : Visibility.Collapsed;
        QuickWalletRow.Visibility = Visibility.Collapsed;
        CategorySection.Visibility = isTransfer ? Visibility.Collapsed : Visibility.Visible;
        QuickCategoryRow.Visibility = Visibility.Collapsed;
        IsPrimaryButtonEnabled = !isTransfer || hasEnoughWallets;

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
        InlineErrorStrip.IsOpen = false;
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
    }

    private void OnDestinationAccountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAccountSwap || _mode != QuickTransactionMode.Transfer || _walletAccounts.Count < 2)
        {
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

        var createRes = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            VaultId: ActiveVaultId,
            Name: name,
            Type: AccountType.Asset,
            SubType: AccountSubType.Bank,
            Currency: currency,
            IsLiquid: true,
            OpeningBalanceMinor: 0));

        if (createRes.IsSuccess && createRes.Value is not null)
        {
            _allAccounts.Add(createRes.Value);
            _walletAccounts.Add(createRes.Value);
            NewWalletNameBox.Text = string.Empty;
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

    private async void OnCreateQuickCategoryClick(object sender, RoutedEventArgs e)
    {
        var name = NewCategoryNameBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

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
        var entryDate = (EntryDatePicker.Date ?? DateTimeOffset.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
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

                if (!string.Equals(currency, destOpt.Value.Account.Currency, StringComparison.OrdinalIgnoreCase))
                {
                    args.Cancel = true;
                    ShowError(_loc.GetString("Error.Validation.CurrencyMismatch", "Hai tài khoản khác loại tiền tệ."));
                    return;
                }

                entryType = EntryType.Transfer;
                description = string.IsNullOrWhiteSpace(DescriptionBox.Text)
                    ? $"{primaryOpt.Value.Account.Name} → {destOpt.Value.Account.Name}"
                    : DescriptionBox.Text.Trim();

                lines =
                [
                    new(destOpt.Value.Account.Id, null, LineDirection.Debit, amountMinor, currency, amountMinor, "1", description),
                    new(primaryOpt.Value.Account.Id, null, LineDirection.Credit, amountMinor, currency, amountMinor, "1", description)
                ];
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

                if (_mode == QuickTransactionMode.Expense)
                {
                    lines =
                    [
                        new(offsetAccount.Id, catOpt?.Value.Id, LineDirection.Debit, amountMinor, currency, amountMinor, "1", description),
                        new(primaryOpt.Value.Account.Id, null, LineDirection.Credit, amountMinor, currency, amountMinor, "1", description)
                    ];
                }
                else
                {
                    lines =
                    [
                        new(primaryOpt.Value.Account.Id, null, LineDirection.Debit, amountMinor, currency, amountMinor, "1", description),
                        new(offsetAccount.Id, catOpt?.Value.Id, LineDirection.Credit, amountMinor, currency, amountMinor, "1", description)
                    ];
                }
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
