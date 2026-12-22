using System.Globalization;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.App.WinUI.Services;
using LedgerVault.App.WinUI.ViewModels;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace LedgerVault.App.WinUI.Views;

public sealed partial class TransactionsPage : Page, IPageShortcutTarget
{
    public TransactionsViewModel ViewModel { get; }
    private readonly LocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ICorrelationContext _correlationContext;

    public TransactionsPage()
    {
        ViewModel = App.Services.GetRequiredService<TransactionsViewModel>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _dialogService = App.Services.GetRequiredService<DialogService>();
        _correlationContext = App.Services.GetRequiredService<ICorrelationContext>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loc.LanguageChanged += OnLanguageChanged;
        ViewModel.ErrorOccurred += OnViewModelErrorOccurred;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizedText();
        await ViewModel.LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        _loc.LanguageChanged -= OnLanguageChanged;
        ViewModel.ErrorOccurred -= OnViewModelErrorOccurred;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Dispose();
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        DispatcherQueue.TryEnqueue(ApplyLocalizedText);
    }

    private void OnViewModelErrorOccurred(object? sender, AppError error)
    {
        DispatcherQueue.TryEnqueue(() => ErrorStateView.SetError(error, _correlationContext.CorrelationId));
    }

    public void OnFocusSearchShortcut() => SearchBox.Focus(FocusState.Programmatic);
    public void OnRefreshShortcut() => _ = ViewModel.LoadAsync();
    public void OnEscapeShortcut() => MasterDetailSplit.CloseDrawer();
    public void OnQuickNewShortcut() => OnNewTransferClick(this, new RoutedEventArgs());

    private async void OnEntrySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntriesListView.SelectedItem is TransactionListItem item)
        {
            await ViewModel.SelectEntryAsync(item);
            MasterDetailSplit.OpenDrawerIfCompact();
        }
    }

    private void ApplyLocalizedText()
    {
        PageShell.Title = _loc.GetString("Transactions.Title", "Transactions & Ledger");
        PageShell.Subtitle = _loc.GetString("Transactions.Subtitle", "Double-entry journal entries with transfer, reconcile lock, reversal, and optimistic locking.");
        MasterDetailSplit.DrawerTitle = _loc.GetString("Transactions.InspectorTitle", "Journal Entry Details");
        InspectorTitleText.Text = _loc.GetString("Transactions.InspectorTitle", "Journal Entry Details");
        InspectorEmptyHint.Text = _loc.GetString("Transactions.InspectorEmpty", "Select a journal entry to inspect balanced Debit/Credit lines.");
        LinesHeadingText.Text = _loc.GetString("Transactions.LinesHeading", "DOUBLE-ENTRY LINES");
        SearchBox.PlaceholderText = _loc.GetString("Transactions.SearchPlaceholder", "Search description or notes...");
        RefreshText.Text = _loc.GetString("Accounts.Refresh", "Refresh");
        NewTransferText.Text = _loc.GetString("Transactions.NewTransfer", "New Transfer");
        VolumeLabel.Text = _loc.GetString("Transactions.VolumeLabel", "POSTED VOLUME (VND)");
        CountLabel.Text = _loc.GetString("Transactions.CountLabel", "JOURNAL ENTRIES");
        EmptyStateView.Title = _loc.GetString("Transactions.EmptyTitle", "No transactions yet");
        EmptyStateView.Description = _loc.GetString("Transactions.Empty", "Create an internal transfer or add opening balances from Accounts & Wallets.");
        EmptyStateView.ActionText = _loc.GetString("Transactions.NewTransfer", "New Transfer");
        FilteredEmptyView.Title = _loc.GetString("Transactions.FilteredEmptyTitle", "No matching entries");
        FilteredEmptyView.Description = _loc.GetString("Transactions.FilteredEmpty", "Try clearing or changing your search query.");
    }

    private async void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            await ViewModel.LoadAsync();
        }
    }

    private async void OnNewTransferClick(object sender, RoutedEventArgs e)
    {
        var accounts = ViewModel.AvailableAccounts.ToList();
        if (accounts.Count < 2)
        {
            await _dialogService.ConfirmAsync(
                XamlRoot,
                _loc.GetString("Transactions.NeedTwoAccountsTitle", "At least 2 accounts required"),
                _loc.GetString("Transactions.NeedTwoAccountsMessage", "Create at least two accounts/wallets before posting an internal transfer."),
                DialogVariant.Standard,
                _loc.GetString("Common.Close", "Close"));
            return;
        }

        var options = accounts.Select(a => new AccountOption<AccountSummary>(a, $"{a.Account.Name} ({a.Account.Currency})")).ToList();

        var fromCombo = new ComboBox
        {
            Header = _loc.GetString("Transactions.FromAccount", "From Account"),
            ItemsSource = options,
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var toCombo = new ComboBox
        {
            Header = _loc.GetString("Transactions.ToAccount", "To Account"),
            ItemsSource = options,
            SelectedIndex = 1,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var amountBox = new TextBox
        {
            Header = _loc.GetString("Transactions.AmountLabel", "Amount (minor/whole units)"),
            PlaceholderText = "100000"
        };
        var descBox = new TextBox
        {
            Header = _loc.GetString("Transactions.DescriptionLabel", "Description"),
            PlaceholderText = _loc.GetString("Transactions.DescriptionPlaceholder", "Internal transfer...")
        };
        var inlineError = new InfoBar
        {
            Severity = InfoBarSeverity.Error,
            IsClosable = false,
            IsOpen = false
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 400 };
        panel.Children.Add(inlineError);
        panel.Children.Add(fromCombo);
        panel.Children.Add(toCombo);
        panel.Children.Add(amountBox);
        panel.Children.Add(descBox);

        var dialog = new ContentDialog
        {
            Title = _loc.GetString("Transactions.NewTransfer", "New Transfer"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Common.Confirm", "Confirm"),
            CloseButtonText = _loc.GetString("Common.Cancel", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        DialogService.ApplyObsidianDialogStyle(dialog);

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            inlineError.IsOpen = false;
            if (fromCombo.SelectedItem is not AccountOption<AccountSummary> fromOpt ||
                toCombo.SelectedItem is not AccountOption<AccountSummary> toOpt)
            {
                args.Cancel = true;
                inlineError.Message = _loc.GetString("Error.Validation.Required", "Please provide all required fields.");
                inlineError.IsOpen = true;
                return;
            }

            if (fromOpt.Value.Account.Id == toOpt.Value.Account.Id)
            {
                args.Cancel = true;
                inlineError.Message = _loc.GetString("Transactions.SameAccountError", "Source and destination accounts must be different.");
                inlineError.IsOpen = true;
                return;
            }

            var currency = fromOpt.Value.Account.Currency;
            if (!string.Equals(currency, toOpt.Value.Account.Currency, StringComparison.OrdinalIgnoreCase))
            {
                args.Cancel = true;
                inlineError.Message = _loc.GetString("Error.Validation.CurrencyMismatch", "Currency mismatch.");
                inlineError.IsOpen = true;
                return;
            }

            if (!AccountsViewModel.TryParseOpeningBalanceMinor(amountBox.Text, currency, out var amountMinor) || amountMinor <= 0)
            {
                args.Cancel = true;
                inlineError.Message = _loc.GetString("Error.Validation.InvalidAmount", "Invalid monetary amount.");
                inlineError.IsOpen = true;
                return;
            }

            var description = string.IsNullOrWhiteSpace(descBox.Text)
                ? $"{fromOpt.Value.Account.Name} -> {toOpt.Value.Account.Name}"
                : descBox.Text.Trim();
            var entryDate = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var deferral = args.GetDeferral();
            try
            {
                var res = await ViewModel.CreateTransferAsync(
                    fromOpt.Value.Account.Id,
                    toOpt.Value.Account.Id,
                    currency,
                    amountMinor,
                    entryDate,
                    description,
                    notes: null);
                if (!res.IsSuccess && res.Error is { } err)
                {
                    args.Cancel = true;
                    inlineError.Message = _loc.GetErrorMessage(err);
                    inlineError.IsOpen = true;
                }
            }
            finally
            {
                deferral.Complete();
            }
        };

        await dialog.ShowAsync();
    }

    private async void OnReconcileClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TransactionListItem item })
        {
            return;
        }

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Transactions.ReconcileTitle", "Reconcile & Lock Entry?"),
            _loc.GetString("Transactions.ReconcileMessage", "Once reconciled, this entry cannot be edited or voided directly (only reversed)."),
            DialogVariant.Standard);
        if (ok)
        {
            await ViewModel.ReconcileAsync(item);
        }
    }

    private async void OnReverseClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TransactionListItem item })
        {
            return;
        }

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Transactions.ReverseTitle", "Reverse Entry?"),
            _loc.GetString("Transactions.ReverseMessage", "A new offsetting reversal entry will be posted atomically."),
            DialogVariant.Danger);
        if (ok)
        {
            await ViewModel.ReverseAsync(item);
        }
    }

    private async void OnVoidClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TransactionListItem item })
        {
            return;
        }

        var ok = await _dialogService.ConfirmAsync(
            XamlRoot,
            _loc.GetString("Transactions.VoidTitle", "Void Entry?"),
            _loc.GetString("Transactions.VoidMessage", "Void this posted journal entry?"),
            DialogVariant.Danger);
        if (ok)
        {
            await ViewModel.VoidAsync(item);
        }
    }
}
