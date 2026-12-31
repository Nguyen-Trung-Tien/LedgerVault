using System.Globalization;
using LedgerVault.App.WinUI.Controls.UI;
using LedgerVault.App.WinUI.Services;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LedgerVault.App.WinUI.Controls.Shared;

/// <summary>
/// Full-featured Batch Wallet Builder dialog:
/// - Grouped template catalog with search, select-group, and "Already exists" duplicate badge.
/// - Per-row inline editing: Name, SubType, Currency (VND/USD), Smart Opening Balance (CurrencyInput),
///   plus Savings (Rate/Term) or CreditCard/Loan (Limit/APR) fields.
/// - Partial-success independent commit with detailed summary report.
/// </summary>
public sealed partial class BatchCreateWalletsDialog : ContentDialog
{
    private sealed record TemplateSpec(string Group, string Label, AccountSubType SubType, string Currency);
    private sealed record SubTypeChoice(AccountSubType Value, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed class QueueRow
    {
        public required Border Card { get; init; }
        public required TextBox NameBox { get; init; }
        public required ComboBox SubTypeCombo { get; init; }
        public required ComboBox CurrencyCombo { get; init; }
        public required CurrencyInput OpeningInput { get; init; }
        public required StackPanel ExtraPanel { get; init; }
        public required SmartNumberInput SavingsRateInput { get; init; }
        public required SmartNumberInput SavingsTermInput { get; init; }
        public required CurrencyInput CreditLimitInput { get; init; }
        public required SmartNumberInput DebtAprInput { get; init; }
        public required TextBlock RowStatusText { get; init; }
    }

    private readonly IAccountService _accountService;
    private readonly IDebtService _debtService;
    private readonly IAssetService _assetService;
    private readonly IVaultService _vaultService;
    private readonly LocalizationService _loc;
    private readonly ToastNotificationService _toast;

    private readonly HashSet<string> _existingNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<QueueRow> _queue = [];
    private string _activeGroup = "ALL";
    private int _createdCount;

    public int CreatedCount => _createdCount;

    private static readonly TemplateSpec[] Catalog =
    [
        new("BANK", "Vietcombank", AccountSubType.Bank, "VND"),
        new("BANK", "Techcombank", AccountSubType.Bank, "VND"),
        new("BANK", "MB Bank", AccountSubType.Bank, "VND"),
        new("BANK", "BIDV", AccountSubType.Bank, "VND"),
        new("BANK", "VietinBank", AccountSubType.Bank, "VND"),
        new("BANK", "ACB", AccountSubType.Bank, "VND"),
        new("BANK", "VPBank", AccountSubType.Bank, "VND"),
        new("BANK", "TPBank", AccountSubType.Bank, "VND"),
        new("BANK", "Sacombank", AccountSubType.Bank, "VND"),
        new("BANK", "Agribank", AccountSubType.Bank, "VND"),
        new("BANK", "USD Bank", AccountSubType.Bank, "USD"),
        new("EWALLET", "Tiền mặt", AccountSubType.Cash, "VND"),
        new("EWALLET", "MoMo", AccountSubType.Cash, "VND"),
        new("EWALLET", "ZaloPay", AccountSubType.Cash, "VND"),
        new("EWALLET", "VNPay", AccountSubType.Cash, "VND"),
        new("EWALLET", "ShopeePay", AccountSubType.Cash, "VND"),
        new("DEBT", "Thẻ tín dụng Visa", AccountSubType.CreditCard, "VND"),
        new("DEBT", "Thẻ tín dụng Mastercard", AccountSubType.CreditCard, "VND"),
        new("DEBT", "Khoản vay mua nhà", AccountSubType.Loan, "VND"),
        new("DEBT", "Khoản vay trả góp", AccountSubType.Loan, "VND"),
        new("SAVINGS", "Sổ tiết kiệm 6T", AccountSubType.Savings, "VND"),
        new("SAVINGS", "Sổ tiết kiệm 12T", AccountSubType.Savings, "VND"),
        new("SAVINGS", "Vàng / SJC", AccountSubType.Gold, "VND"),
        new("SAVINGS", "Chứng khoán", AccountSubType.Investment, "VND")
    ];

    public BatchCreateWalletsDialog()
    {
        _accountService = App.Services.GetRequiredService<IAccountService>();
        _debtService = App.Services.GetRequiredService<IDebtService>();
        _assetService = App.Services.GetRequiredService<IAssetService>();
        _vaultService = App.Services.GetRequiredService<IVaultService>();
        _loc = App.Services.GetRequiredService<LocalizationService>();
        _toast = App.Services.GetRequiredService<ToastNotificationService>();

        InitializeComponent();
        ApplyLocalizedText();
        Loaded += OnLoaded;
        PrimaryButtonClick += OnPrimaryButtonClick;
    }

    private string ActiveVaultId =>
        string.IsNullOrWhiteSpace(_vaultService.ActiveVaultId) ? "default" : _vaultService.ActiveVaultId;

    private void ApplyLocalizedText()
    {
        Title = _loc.GetString("Accounts.BatchAddTitle", "Tạo nhiều ví & tài khoản");
        PrimaryButtonText = _loc.GetString("Accounts.Batch.CreateAllBtn", "Tạo tất cả");
        CloseButtonText = _loc.GetString("Common.Cancel", "Hủy");
        SearchTemplateBox.PlaceholderText = _loc.GetString("Accounts.Batch.SearchPlaceholder", "Tìm nhanh mẫu ví...");
        SelectGroupText.Text = _loc.GetString("Accounts.Batch.SelectGroup", "Chọn cả nhóm");
        ClearQueueText.Text = _loc.GetString("Accounts.Batch.ClearQueue", "Xóa hết");
        AddCustomRowText.Text = _loc.GetString("Accounts.Batch.AddCustomRow", "Thêm dòng tùy chỉnh");
        UpdateQueueHeading();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        DialogService.ApplyObsidianDialogStyle(this, DialogSize.Wide);
        if (XamlRoot is { Size.Height: > 0 } root)
        {
            var avail = Math.Max(260, root.Size.Height - 240);
            QueueScroll.MaxHeight = avail;
            CatalogScroll.MaxHeight = Math.Max(200, avail - 76);
        }
        var listRes = await _accountService.ListAccountsAsync(ActiveVaultId, includeArchived: true);
        _existingNames.Clear();
        if (listRes.IsSuccess && listRes.Value is not null)
        {
            foreach (var a in listRes.Value)
            {
                _existingNames.Add(a.Account.Name.Trim());
            }
        }

        BuildGroupChips();
        RebuildTemplateCatalog();
        UpdatePrimaryState();
    }

    private void BuildGroupChips()
    {
        GroupChipsPanel.Children.Clear();
        (string Key, string Label)[] groups =
        [
            ("ALL", _loc.GetString("Accounts.Batch.Group.All", "Tất cả")),
            ("BANK", _loc.GetString("Accounts.Batch.Group.Bank", "Ngân hàng")),
            ("EWALLET", _loc.GetString("Accounts.Batch.Group.EWallet", "Ví điện tử & Tiền mặt")),
            ("DEBT", _loc.GetString("Accounts.Batch.Group.Debt", "Thẻ & Vay")),
            ("SAVINGS", _loc.GetString("Accounts.Batch.Group.Savings", "Tiết kiệm & Đầu tư"))
        ];

        var style = Microsoft.UI.Xaml.Application.Current.Resources["LedgerToggleButtonStyle"] as Style;
        foreach (var g in groups)
        {
            var btn = new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton
            {
                Content = g.Label,
                Tag = g.Key,
                IsChecked = string.Equals(_activeGroup, g.Key, StringComparison.Ordinal),
                MinHeight = 26,
                Padding = new Thickness(10, 2, 10, 2),
                FontSize = 11.5,
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1)
            };
            if (style is not null) btn.Style = style;
            btn.Click += (_, _) =>
            {
                _activeGroup = g.Key;
                BuildGroupChips();
                RebuildTemplateCatalog();
            };
            GroupChipsPanel.Children.Add(btn);
        }
    }

    private IEnumerable<TemplateSpec> GetVisibleTemplates()
    {
        var query = SearchTemplateBox.Text?.Trim() ?? string.Empty;
        return Catalog.Where(t =>
            (string.Equals(_activeGroup, "ALL", StringComparison.Ordinal) || string.Equals(t.Group, _activeGroup, StringComparison.Ordinal))
            && (string.IsNullOrEmpty(query) || t.Label.Contains(query, StringComparison.OrdinalIgnoreCase)));
    }

    private void RebuildTemplateCatalog()
    {
        TemplateCatalogPanel.Children.Clear();
        var btnStyle = Microsoft.UI.Xaml.Application.Current.Resources["LedgerButtonStyle"] as Style;
        var existsBadge = _loc.GetString("Accounts.Batch.AlreadyExists", "Đã có");

        foreach (var spec in GetVisibleTemplates())
        {
            var alreadyExists = _existingNames.Contains(spec.Label);
            var inQueue = _queue.Any(q => string.Equals(q.NameBox.Text?.Trim(), spec.Label, StringComparison.OrdinalIgnoreCase));
            var content = alreadyExists
                ? $"{spec.Label} · {existsBadge}"
                : inQueue ? $"✓ {spec.Label}" : $"+ {spec.Label}";

            var btn = new Button
            {
                Content = content,
                MinHeight = 26,
                Padding = new Thickness(9, 2, 9, 2),
                FontSize = 11.5,
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
                Opacity = alreadyExists ? 0.65 : 1.0
            };
            if (btnStyle is not null) btn.Style = btnStyle;

            var captured = spec;
            btn.Click += (_, _) =>
            {
                var existingRow = _queue.FirstOrDefault(q => string.Equals(q.NameBox.Text?.Trim(), captured.Label, StringComparison.OrdinalIgnoreCase));
                if (existingRow is not null)
                {
                    RemoveRow(existingRow);
                }
                else
                {
                    AddRow(captured.Label, captured.SubType, captured.Currency);
                }
                RebuildTemplateCatalog();
            };
            TemplateCatalogPanel.Children.Add(btn);
        }
    }

    private void OnSearchTemplateChanged(object sender, TextChangedEventArgs e) => RebuildTemplateCatalog();

    private void OnSelectGroupClick(object sender, RoutedEventArgs e)
    {
        foreach (var spec in GetVisibleTemplates())
        {
            if (_existingNames.Contains(spec.Label)) continue;
            if (_queue.Any(q => string.Equals(q.NameBox.Text?.Trim(), spec.Label, StringComparison.OrdinalIgnoreCase))) continue;
            AddRow(spec.Label, spec.SubType, spec.Currency);
        }
        RebuildTemplateCatalog();
    }

    private void OnClearQueueClick(object sender, RoutedEventArgs e)
    {
        _queue.Clear();
        QueueRowsPanel.Children.Clear();
        ReportStrip.IsOpen = false;
        UpdateQueueHeading();
        UpdatePrimaryState();
        RebuildTemplateCatalog();
    }

    private void OnAddCustomRowClick(object sender, RoutedEventArgs e)
    {
        AddRow(string.Empty, AccountSubType.Cash, "VND");
    }

    private void AddRow(string name, AccountSubType subType, string currency)
    {
        var card = new Border
        {
            Background = ThemeService.ResolveBrush("Brush.Surface.L2", ActualTheme),
            BorderBrush = ThemeService.ResolveBrush("Brush.Border.Hairline", ActualTheme),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10)
        };

        var subTypeOptions = new List<SubTypeChoice>
        {
            new(AccountSubType.Cash, _loc.GetString("Accounts.SubType.Cash", "Tiền mặt")),
            new(AccountSubType.Bank, _loc.GetString("Accounts.SubType.Bank", "Ngân hàng")),
            new(AccountSubType.CreditCard, _loc.GetString("Accounts.SubType.CreditCard", "Thẻ tín dụng")),
            new(AccountSubType.Savings, _loc.GetString("Accounts.SubType.Savings", "Tiết kiệm")),
            new(AccountSubType.Investment, _loc.GetString("Accounts.SubType.Investment", "Đầu tư")),
            new(AccountSubType.Gold, _loc.GetString("Accounts.SubType.Gold", "Vàng")),
            new(AccountSubType.Loan, _loc.GetString("Accounts.SubType.Loan", "Khoản vay"))
        };

        var nameBox = new TextBox
        {
            Text = name,
            PlaceholderText = _loc.GetString("Accounts.NamePlaceholder", "Tên ví / tài khoản..."),
            Style = Microsoft.UI.Xaml.Application.Current.Resources["LedgerTextBoxStyle"] as Style
        };
        var subTypeCombo = new ComboBox
        {
            ItemsSource = subTypeOptions,
            SelectedIndex = Math.Max(0, subTypeOptions.FindIndex(s => s.Value == subType)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Style = Microsoft.UI.Xaml.Application.Current.Resources["LedgerComboBoxStyle"] as Style
        };
        var currencyCombo = new ComboBox
        {
            ItemsSource = new[] { "VND", "USD" },
            SelectedIndex = string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            Width = 76,
            Style = Microsoft.UI.Xaml.Application.Current.Resources["LedgerComboBoxStyle"] as Style
        };
        var openingInput = new CurrencyInput
        {
            CurrencyCode = currency,
            Header = _loc.GetString("Accounts.OpeningBalanceHeaderVnd", "Số dư đầu kỳ")
        };

        var savingsRateInput = new SmartNumberInput
        {
            Header = _loc.GetString("Savings.Dialog.AnnualRate", "Lãi suất năm (%)"),
            Minimum = 0, Maximum = 100, Step = 0.1m, DefaultValue = 6, Value = 6, Suffix = "%"
        };
        var savingsTermInput = new SmartNumberInput
        {
            Header = _loc.GetString("Savings.Dialog.TermMonths", "Kỳ hạn (tháng)"),
            Minimum = 0, Maximum = 120, DefaultValue = 6, IsInteger = true, Value = 6, Suffix = "T"
        };
        var creditLimitInput = new CurrencyInput
        {
            CurrencyCode = currency,
            Header = _loc.GetString("Debts.Dialog.CreditLimit", "Hạn mức tín dụng")
        };
        var debtAprInput = new SmartNumberInput
        {
            Header = _loc.GetString("Debts.Dialog.Apr", "Lãi suất năm (%)"),
            Minimum = 0, Maximum = 100, Step = 0.5m, DefaultValue = 24, Value = 24, Suffix = "%"
        };

        var extraPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var rowStatusText = new TextBlock
        {
            FontSize = 11,
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeService.ResolveBrush("Brush.Status.Expense", ActualTheme)
        };

        var removeBtn = new Button
        {
            Style = Microsoft.UI.Xaml.Application.Current.Resources["LedgerDangerButtonStyle"] as Style,
            MinHeight = 30, Height = 30, MinWidth = 30, Padding = new Thickness(0),
            Content = new FontIcon { Glyph = "\uE74D", FontSize = 11 }
        };

        var topGrid = new Grid { ColumnSpacing = 6 };
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(nameBox, 0);
        Grid.SetColumn(subTypeCombo, 1);
        Grid.SetColumn(currencyCombo, 2);
        Grid.SetColumn(removeBtn, 3);
        topGrid.Children.Add(nameBox);
        topGrid.Children.Add(subTypeCombo);
        topGrid.Children.Add(currencyCombo);
        topGrid.Children.Add(removeBtn);

        var root = new StackPanel { Spacing = 6 };
        root.Children.Add(topGrid);
        root.Children.Add(openingInput);
        root.Children.Add(extraPanel);
        root.Children.Add(rowStatusText);
        card.Child = root;

        var row = new QueueRow
        {
            Card = card,
            NameBox = nameBox,
            SubTypeCombo = subTypeCombo,
            CurrencyCombo = currencyCombo,
            OpeningInput = openingInput,
            ExtraPanel = extraPanel,
            SavingsRateInput = savingsRateInput,
            SavingsTermInput = savingsTermInput,
            CreditLimitInput = creditLimitInput,
            DebtAprInput = debtAprInput,
            RowStatusText = rowStatusText
        };

        void SyncExtraFields()
        {
            extraPanel.Children.Clear();
            var st = (subTypeCombo.SelectedItem as SubTypeChoice)?.Value ?? AccountSubType.Cash;
            if (st == AccountSubType.Savings)
            {
                extraPanel.Children.Add(savingsRateInput);
                extraPanel.Children.Add(savingsTermInput);
                extraPanel.Visibility = Visibility.Visible;
            }
            else if (st is AccountSubType.CreditCard or AccountSubType.Loan)
            {
                extraPanel.Children.Add(creditLimitInput);
                extraPanel.Children.Add(debtAprInput);
                extraPanel.Visibility = Visibility.Visible;
            }
            else
            {
                extraPanel.Visibility = Visibility.Collapsed;
            }
        }

        subTypeCombo.SelectionChanged += (_, _) => SyncExtraFields();
        currencyCombo.SelectionChanged += (_, _) =>
        {
            var cur = currencyCombo.SelectedItem as string ?? "VND";
            openingInput.CurrencyCode = cur;
            creditLimitInput.CurrencyCode = cur;
        };
        nameBox.TextChanged += (_, _) =>
        {
            ValidateRowInline(row);
            UpdatePrimaryState();
        };
        removeBtn.Click += (_, _) =>
        {
            RemoveRow(row);
            RebuildTemplateCatalog();
        };

        SyncExtraFields();
        _queue.Add(row);
        QueueRowsPanel.Children.Add(card);
        ValidateRowInline(row);
        UpdateQueueHeading();
        UpdatePrimaryState();
    }

    private void RemoveRow(QueueRow row)
    {
        _queue.Remove(row);
        QueueRowsPanel.Children.Remove(row.Card);
        UpdateQueueHeading();
        UpdatePrimaryState();
    }

    private void ValidateRowInline(QueueRow row)
    {
        var trimmed = row.NameBox.Text?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(trimmed) && _existingNames.Contains(trimmed))
        {
            row.RowStatusText.Text = _loc.GetString("Accounts.Batch.DuplicateWarning", "Tên ví đã tồn tại trong két — sẽ bỏ qua khi tạo.");
            row.RowStatusText.Visibility = Visibility.Visible;
        }
        else
        {
            row.RowStatusText.Text = string.Empty;
            row.RowStatusText.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateQueueHeading()
    {
        QueueHeadingText.Text = _loc.Format("Accounts.Batch.QueueCount", "DANH SÁCH SẼ TẠO ({0})", _queue.Count);
    }

    private void UpdatePrimaryState()
    {
        IsPrimaryButtonEnabled = _queue.Count > 0;
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_queue.Count == 0)
        {
            args.Cancel = true;
            return;
        }

        var deferral = args.GetDeferral();
        try
        {
            var succeeded = new List<QueueRow>();
            var skipped = 0;
            var total = _queue.Count;
            var today = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            foreach (var row in _queue.ToList())
            {
                var name = row.NameBox.Text?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                {
                    skipped++;
                    row.RowStatusText.Text = _loc.GetString("Accounts.ValidationNameRequired", "Vui lòng nhập tên ví.");
                    row.RowStatusText.Visibility = Visibility.Visible;
                    continue;
                }

                if (_existingNames.Contains(name))
                {
                    skipped++;
                    row.RowStatusText.Text = _loc.GetString("Accounts.Batch.DuplicateWarning", "Tên ví đã tồn tại trong két — đã bỏ qua.");
                    row.RowStatusText.Visibility = Visibility.Visible;
                    continue;
                }

                var subType = (row.SubTypeCombo.SelectedItem as SubTypeChoice)?.Value ?? AccountSubType.Cash;
                var isLiability = subType is AccountSubType.CreditCard or AccountSubType.Loan;
                var accType = isLiability ? AccountType.Liability : AccountType.Asset;
                var isLiquid = subType is AccountSubType.Cash or AccountSubType.Bank;
                var currency = row.CurrencyCombo.SelectedItem as string ?? "VND";
                row.OpeningInput.TryParseMinor(out var openingMinor);

                var res = await _accountService.CreateAccountAsync(new CreateAccountRequest(
                    ActiveVaultId,
                    name,
                    accType,
                    subType,
                    currency,
                    isLiquid,
                    Math.Max(0L, openingMinor)));

                if (!res.IsSuccess || res.Value is null)
                {
                    skipped++;
                    row.RowStatusText.Text = res.Error is { } err ? _loc.GetErrorMessage(err) : _loc.GetString("Error.Internal.Unexpected", "Lỗi");
                    row.RowStatusText.Visibility = Visibility.Visible;
                    continue;
                }

                _existingNames.Add(name);
                _createdCount++;
                succeeded.Add(row);

                if (subType == AccountSubType.Savings)
                {
                    _ = await _assetService.UpsertSavingsProfileAsync(new UpsertSavingsProfileRequest(
                        ActiveVaultId,
                        res.Value.Account.Id,
                        Math.Max(0L, openingMinor),
                        row.SavingsRateInput.Value,
                        0.1m,
                        Math.Max(0, row.SavingsTermInput.IntValue),
                        today,
                        SavingsRolloverMode.None));
                }
                else if (isLiability)
                {
                    row.CreditLimitInput.TryParseMinor(out var limitMinor);
                    _ = await _debtService.UpsertDebtProfileAsync(new UpsertDebtProfileRequest(
                        ActiveVaultId,
                        res.Value.Account.Id,
                        Math.Max(0L, limitMinor),
                        20,
                        5,
                        row.DebtAprInput.Value,
                        0L));
                }
            }

            foreach (var done in succeeded)
            {
                _queue.Remove(done);
                QueueRowsPanel.Children.Remove(done.Card);
            }

            UpdateQueueHeading();
            UpdatePrimaryState();
            RebuildTemplateCatalog();

            if (skipped > 0)
            {
                args.Cancel = true;
                ReportStrip.Severity = NoticeSeverity.Warning;
                ReportStrip.Message = _loc.Format("Accounts.Batch.PartialReport", "Đã tạo {0}/{1} ví thành công · Bỏ qua {2} ví trùng hoặc lỗi.", succeeded.Count, total, skipped);
                ReportStrip.IsOpen = true;
            }
            else if (succeeded.Count > 0)
            {
                _toast.ShowSuccess(_loc.Format("Accounts.BatchAddSuccess", "Đã tạo thành công {0} ví / tài khoản mới.", succeeded.Count));
            }
        }
        finally
        {
            deferral.Complete();
        }
    }
}
