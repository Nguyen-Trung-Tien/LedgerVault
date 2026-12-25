using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure.Concurrency;
using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Import;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Integration;

public sealed class WorkflowRemakeRegressionTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_remake_reg_{Guid.NewGuid():N}");

    private (
        AppPaths Paths,
        DpapiKeyStore KeyStore,
        SettingsStore Settings,
        SqliteConnectionFactory Factory,
        AuditLogService AuditLog,
        DatabaseBootstrapper Bootstrapper,
        LedgerService Ledger,
        AccountService Accounts,
        DebtService Debts,
        StatementImportService ImportSvc) CreateFixture()
    {
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, new CorrelationContext(), factory,
            new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance),
            new SeedRunner(factory, NullLogger<SeedRunner>.Instance),
            auditLog, NullLogger<DatabaseBootstrapper>.Instance);
        var ledger = new LedgerService(factory, NullLogger<LedgerService>.Instance);
        var accounts = new AccountService(factory, ledger, NullLogger<AccountService>.Instance);
        var debts = new DebtService(factory, accounts, NullLogger<DebtService>.Instance);
        var guard = new FileSystemGuard(new SafePathValidator(), NullLogger<FileSystemGuard>.Instance);
        var runner = new BackgroundTaskRunner(NullLogger<BackgroundTaskRunner>.Instance);
        var importSvc = new StatementImportService(factory, ledger, auditLog, runner, NullLogger<StatementImportService>.Instance, guard);
        return (paths, keyStore, settings, factory, auditLog, bootstrapper, ledger, accounts, debts, importSvc);
    }

    [Fact]
    public async Task StatementImport_LiabilityCreditCard_RoutesDebitAndCreditCorrectly()
    {
        const string vaultId = "cc-import-fix";
        var (_, _, settings, factory, _, bootstrapper, _, accounts, _, importSvc) = CreateFixture();
        using var _s = settings;
        using var _f = factory;

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var cardRes = await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Visa Card", AccountType.Liability, AccountSubType.CreditCard, "VND"));
        var expRes = await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Expenses", AccountType.Expense, AccountSubType.Cash, "VND"));
        Assert.True(cardRes.IsSuccess && expRes.IsSuccess);

        var csvPath = Path.Combine(_tempRoot, "cc.csv");
        await File.WriteAllTextAsync(csvPath, """
            Date,Description,Amount
            2026-12-01,Card Purchase Coffee,-500000
            2026-12-02,Card Bill Payment,+200000
            """);

        var preview = await importSvc.PreviewCsvAsync(vaultId, csvPath, new CsvColumnMapping());
        Assert.True(preview.IsSuccess);

        var commit = await importSvc.CommitImportAsync(vaultId, cardRes.Value!.Account.Id, expRes.Value!.Account.Id, preview.Value!);
        Assert.True(commit.IsSuccess);
        Assert.Equal(2, commit.Value!.ImportedRows);

        // Liability normal balance is CREDIT: -500k purchase increases debt (+500k), +200k payment reduces debt (-200k) => +300,000 VND owed
        var list = await accounts.ListAccountsAsync(vaultId);
        Assert.Equal(300_000L, list.Value!.Single(a => a.Account.Id == cardRes.Value.Account.Id).CurrentBalanceMinor);
    }

    [Fact]
    public async Task CrossCurrencyTransfer_UsdToVnd_BalancesAndAccountCurrencyMismatchRejected()
    {
        const string vaultId = "fx-transfer-test";
        var (_, _, settings, factory, _, bootstrapper, ledger, accounts, _, _) = CreateFixture();
        using var _s = settings;
        using var _f = factory;

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var vndWallet = (await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "VND Bank", AccountType.Asset, AccountSubType.Bank, "VND"))).Value!;
        var usdWallet = (await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "USD Bank", AccountType.Asset, AccountSubType.Bank, "USD"))).Value!;

        // Valid FX transfer: 100 USD ($100.00 = 10000 cents) -> 2,500,000 VND (rate = 250 on minor units)
        var fxRes = await ledger.PostJournalEntryAsync(new PostJournalEntryRequest(
            VaultId: vaultId,
            EntryDate: "2026-12-10",
            Description: "FX Transfer USD to VND",
            EntryType: EntryType.Transfer,
            Lines:
            [
                new(vndWallet.Account.Id, null, LineDirection.Debit, 2_500_000, "VND", 2_500_000, "1", "Receive VND"),
                new(usdWallet.Account.Id, null, LineDirection.Credit, 10_000, "USD", 2_500_000, "250", "Send USD")
            ]));
        Assert.True(fxRes.IsSuccess, fxRes.Error?.Code);

        // Invalid: posting USD line into VND account must fail with ValidationCurrencyMismatch
        var mismatchRes = await ledger.PostJournalEntryAsync(new PostJournalEntryRequest(
            VaultId: vaultId,
            EntryDate: "2026-12-11",
            Description: "Bad Currency Line",
            EntryType: EntryType.Transfer,
            Lines:
            [
                new(vndWallet.Account.Id, null, LineDirection.Debit, 10_000, "USD", 2_500_000, "250", "Bad"),
                new(usdWallet.Account.Id, null, LineDirection.Credit, 10_000, "USD", 2_500_000, "250", "Bad")
            ]));
        Assert.False(mismatchRes.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationCurrencyMismatch, mismatchRes.Error?.Code);
    }

    [Fact]
    public async Task SqlPaging_ReturnsAccurateTotalCountAndSlices()
    {
        const string vaultId = "sql-paging-test";
        var (_, _, settings, factory, _, bootstrapper, ledger, accounts, _, _) = CreateFixture();
        using var _s = settings;
        using var _f = factory;

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);
        var cash = (await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Cash", AccountType.Asset, AccountSubType.Cash, "VND"))).Value!;
        var exp = (await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Food", AccountType.Expense, AccountSubType.Cash, "VND"))).Value!;

        for (var i = 1; i <= 25; i++)
        {
            var r = await ledger.PostJournalEntryAsync(new PostJournalEntryRequest(
                vaultId,
                $"2026-12-{Math.Min(28, i):D2}",
                $"Entry {i}",
                EntryType.Standard,
                [
                    new(exp.Account.Id, null, LineDirection.Debit, 10_000, "VND", 10_000, "1", "Food"),
                    new(cash.Account.Id, null, LineDirection.Credit, 10_000, "VND", 10_000, "1", "Cash")
                ]));
            Assert.True(r.IsSuccess);
        }

        var page1 = await ledger.ListJournalEntriesPagedAsync(vaultId, page: 1, pageSize: 10);
        var page3 = await ledger.ListJournalEntriesPagedAsync(vaultId, page: 3, pageSize: 10);
        Assert.True(page1.IsSuccess && page3.IsSuccess);
        Assert.Equal(25, page1.Value!.TotalCount);
        Assert.Equal(10, page1.Value.Items.Count);
        Assert.Equal(5, page3.Value!.Items.Count);
    }

    [Fact]
    public async Task DebtPayment_SplitsPrincipalAndInterest_AndIncrementsInstallment()
    {
        const string vaultId = "debt-pay-test";
        var (_, _, settings, factory, _, bootstrapper, _, accounts, debts, _) = CreateFixture();
        using var _s = settings;
        using var _f = factory;

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);
        var bank = (await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Bank", AccountType.Asset, AccountSubType.Bank, "VND", OpeningBalanceMinor: 10_000_000))).Value!;
        var loan = (await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Installment Loan", AccountType.Liability, AccountSubType.Loan, "VND", OpeningBalanceMinor: 6_000_000))).Value!;
        _ = (await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Interest Exp", AccountType.Expense, AccountSubType.Cash, "VND"))).Value!;

        Assert.True((await debts.UpsertDebtProfileAsync(new UpsertDebtProfileRequest(
            vaultId, loan.Account.Id, 6_000_000, 20, 5, 12m, 1_000_000, TotalInstallments: 6, PaidInstallments: 1))).IsSuccess);

        var payRes = await debts.RecordDebtPaymentAsync(new RecordDebtPaymentRequest(
            VaultId: vaultId,
            DebtAccountId: loan.Account.Id,
            PaymentAccountId: bank.Account.Id,
            PrincipalMinor: 1_000_000,
            InterestMinor: 60_000,
            Currency: "VND",
            EntryDate: "2026-12-20",
            IncrementInstallment: true,
            Notes: "Installment #2"));
        Assert.True(payRes.IsSuccess, payRes.Error?.Code);

        var ov = await debts.GetOverviewAsync(vaultId);
        Assert.True(ov.IsSuccess);
        var item = ov.Value!.Debts.Single(d => d.AccountId == loan.Account.Id);
        Assert.Equal(5_000_000L, item.CurrentBalanceMinor);
        Assert.Equal(2, item.PaidInstallments);

        var accList = await accounts.ListAccountsAsync(vaultId);
        Assert.Equal(8_940_000L, accList.Value!.Single(a => a.Account.Id == bank.Account.Id).CurrentBalanceMinor);
    }

    [Fact]
    public async Task DeleteAccount_AllowsDeletingOpeningBalanceOnly_BlocksRealTransactions()
    {
        const string vaultId = "del-acc-opening-test";
        var (_, _, settings, factory, _, bootstrapper, ledger, accounts, _, _) = CreateFixture();
        using var _s = settings;
        using var _f = factory;

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        // 1. Account with ONLY an Opening Balance should delete cleanly along with its OPENING entry.
        var tempWallet = (await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Temp Wallet", AccountType.Asset, AccountSubType.Cash, "VND", OpeningBalanceMinor: 500_000))).Value!;
        var delOpeningRes = await accounts.DeleteAccountAsync(vaultId, tempWallet.Account.Id, tempWallet.Account.Version);
        Assert.True(delOpeningRes.IsSuccess, delOpeningRes.Error?.Code);

        var remaining = await accounts.ListAccountsAsync(vaultId);
        Assert.DoesNotContain(remaining.Value!, a => a.Account.Id == tempWallet.Account.Id);

        // Verify no orphan OPENING entry remains
        var entriesAfter = await ledger.ListJournalEntriesAsync(vaultId);
        Assert.DoesNotContain(entriesAfter.Value!, e => e.Entry.EntryType == EntryType.Opening);

        // 2. Account with a REAL transaction must still be blocked with LedgerAccountHasEntries.
        var activeWallet = (await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Active Bank", AccountType.Asset, AccountSubType.Bank, "VND"))).Value!;
        var expAcc = (await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Food", AccountType.Expense, AccountSubType.Cash, "VND"))).Value!;
        Assert.True((await ledger.PostJournalEntryAsync(new PostJournalEntryRequest(
            vaultId, "2026-12-25", "Lunch", EntryType.Standard,
            [
                new(expAcc.Account.Id, null, LineDirection.Debit, 50_000, "VND", 50_000, "1", "Lunch"),
                new(activeWallet.Account.Id, null, LineDirection.Credit, 50_000, "VND", 50_000, "1", "Lunch")
            ]))).IsSuccess);

        var delRealRes = await accounts.DeleteAccountAsync(vaultId, activeWallet.Account.Id, activeWallet.Account.Version);
        Assert.False(delRealRes.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerAccountHasEntries, delRealRes.Error?.Code);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }
}
