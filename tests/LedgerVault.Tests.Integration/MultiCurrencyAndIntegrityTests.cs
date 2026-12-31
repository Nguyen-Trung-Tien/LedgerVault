using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Enums;
using LedgerVault.Domain.Primitives;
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

public sealed class MultiCurrencyAndIntegrityTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_mc_{Guid.NewGuid():N}");

    [Fact]
    public async Task MarkToMarketNetWorth_HasZeroGhostBalance_AfterFxRoundTrip()
    {
        const string vaultId = "fx-mtm";
        var (factory, bootstrapper, accountSvc, ledgerSvc, fxSvc, healthSvc) = CreateCoreServices();
        using var _ = factory;
        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var vndBank = (await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "VCB VND", AccountType.Asset, AccountSubType.Bank, "VND", true, 50_000_000))).Value!.Account;
        var usdBank = (await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "VCB USD", AccountType.Asset, AccountSubType.Bank, "USD", true, 0))).Value!.Account;

        // 1. Transfer 24,000,000 VND -> $1,000.00 USD (rate 24,000 major/major)
        var fxIn = await ledgerSvc.PostJournalEntryAsync(new PostJournalEntryRequest(
            vaultId, "2026-04-01", "Buy $1,000", EntryType.Transfer,
            [
                new(usdBank.Id, null, LineDirection.Debit, 100_000, "USD", 24_000_000, "24000"),
                new(vndBank.Id, null, LineDirection.Credit, 24_000_000, "VND", 24_000_000, "1")
            ]));
        Assert.True(fxIn.IsSuccess);

        // 2. Rate rises to 26,000. Transfer all $1,000.00 USD -> 26,000,000 VND
        var fxOut = await ledgerSvc.PostJournalEntryAsync(new PostJournalEntryRequest(
            vaultId, "2026-04-10", "Sell $1,000", EntryType.Transfer,
            [
                new(vndBank.Id, null, LineDirection.Debit, 26_000_000, "VND", 26_000_000, "1"),
                new(usdBank.Id, null, LineDirection.Credit, 100_000, "USD", 26_000_000, "26000")
            ]));
        Assert.True(fxOut.IsSuccess);

        // 3. USD Bank balance is $0.00, VND Bank balance is 52,000,000 VND.
        // Mark-to-Market Net Worth MUST be exactly 52,000,000 VND (NO ghost -2,000,000 on empty USD account!).
        var snap = await healthSvc.GetSnapshotAsync(vaultId);
        Assert.True(snap.IsSuccess);
        Assert.Equal(52_000_000L, snap.Value!.TotalAssetsMinor);
        Assert.Equal(52_000_000L, snap.Value!.NetWorthMinor);

        // 4. Canonical FX rate recorded in exchange_rates is 26,000 (NOT 260!)
        var latestRate = await fxSvc.GetLatestRateAsync(vaultId, "USD", "VND");
        Assert.True(latestRate.IsSuccess);
        Assert.Equal(26_000m, latestRate.Value);

        // 5. Creating a new $1,000 USD account uses 26,000 => base_amount_minor = 26,000,000 (not 260,000!)
        var usd2 = await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "USD Savings", AccountType.Asset, AccountSubType.Bank, "USD", true, 100_000));
        Assert.True(usd2.IsSuccess);
        var snap2 = await healthSvc.GetSnapshotAsync(vaultId);
        Assert.Equal(78_000_000L, snap2.Value!.NetWorthMinor);
    }

    [Fact]
    public async Task ArchiveAccount_RejectsNonZeroBalance_AndAllowsZeroBalance()
    {
        const string vaultId = "archive-nonzero";
        var (factory, bootstrapper, accountSvc, ledgerSvc, _, _) = CreateCoreServices();
        using var _ = factory;
        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var bank = (await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Bank A", AccountType.Asset, AccountSubType.Bank, "VND", true, 10_000_000))).Value!.Account;
        var wallet = (await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Wallet B", AccountType.Asset, AccountSubType.Cash, "VND", true, 0))).Value!.Account;

        // Archiving account with 10,000,000 VND balance must fail
        var blocked = await accountSvc.SetArchivedAsync(vaultId, bank.Id, isArchived: true, bank.Version);
        Assert.False(blocked.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerAccountNonZeroBalance, blocked.Error?.Code);

        // Transfer balance out so Bank A == 0, then archive succeeds
        var tr = await ledgerSvc.PostJournalEntryAsync(new PostJournalEntryRequest(
            vaultId, "2026-04-12", "Drain Bank A", EntryType.Transfer,
            [
                new(wallet.Id, null, LineDirection.Debit, 10_000_000, "VND", 10_000_000, "1"),
                new(bank.Id, null, LineDirection.Credit, 10_000_000, "VND", 10_000_000, "1")
            ]));
        Assert.True(tr.IsSuccess);

        var ok = await accountSvc.SetArchivedAsync(vaultId, bank.Id, isArchived: true, bank.Version);
        Assert.True(ok.IsSuccess);
        Assert.True(ok.Value!.IsArchived);
    }

    [Fact]
    public async Task SavingsSettlement_IsIdempotent_AndValidatesPayoutCurrency()
    {
        const string vaultId = "savings-idempotent";
        var (factory, bootstrapper, accountSvc, _, _, _) = CreateCoreServices();
        using var _ = factory;
        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var assetSvc = new AssetService(factory, accountSvc, NullLogger<AssetService>.Instance);
        var vndBank = (await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "VCB VND", AccountType.Asset, AccountSubType.Bank, "VND", true, 0))).Value!.Account;
        var usdBank = (await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "VCB USD", AccountType.Asset, AccountSubType.Bank, "USD", true, 0))).Value!.Account;
        var sav = (await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "So Tiet Kiem 6T", AccountType.Asset, AccountSubType.Savings, "VND", true, 100_000_000))).Value!.Account;

        Assert.True((await assetSvc.UpsertSavingsProfileAsync(new UpsertSavingsProfileRequest(
            vaultId, sav.Id, 100_000_000, 6.0m, 0.1m, 6, "2026-01-01", SavingsRolloverMode.None, vndBank.Id))).IsSuccess);

        // 1. Mismatched currency payout must be rejected
        var badCur = await assetSvc.SettleSavingsAsync(new SettleSavingsRequest(
            vaultId, sav.Id, "2026-07-01", SavingsSettlementMode.Withdraw, 3_000_000, usdBank.Id, "Mismatch test"));
        Assert.False(badCur.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationCurrencyMismatch, badCur.Error?.Code);

        // 2. Valid settlement succeeds once
        var first = await assetSvc.SettleSavingsAsync(new SettleSavingsRequest(
            vaultId, sav.Id, "2026-07-01", SavingsSettlementMode.Withdraw, 3_000_000, vndBank.Id, "Maturity"));
        Assert.True(first.IsSuccess);

        // 3. Second settlement click MUST fail with SavingsAlreadySettled (no duplicate 3M interest!)
        var second = await assetSvc.SettleSavingsAsync(new SettleSavingsRequest(
            vaultId, sav.Id, "2026-07-01", SavingsSettlementMode.Withdraw, 3_000_000, vndBank.Id, "Double click"));
        Assert.False(second.IsSuccess);
        Assert.Equal(ErrorCodes.SavingsAlreadySettled, second.Error?.Code);

        var accounts = (await accountSvc.ListAccountsAsync(vaultId)).Value!;
        Assert.Equal(103_000_000L, accounts.Single(a => a.Account.Id == vndBank.Id).CurrentBalanceMinor);
        Assert.Equal(0L, accounts.Single(a => a.Account.Id == sav.Id).CurrentBalanceMinor);
    }

    [Fact]
    public async Task StatementImport_KeepsIdenticalSameDayTransactions_DedupsReimport_AndRollsBackAtomically()
    {
        const string vaultId = "import-dedup";
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        var correlation = new CorrelationContext();
        using var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var migrationRunner = new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance);
        var seedRunner = new SeedRunner(factory, NullLogger<SeedRunner>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, correlation, factory, migrationRunner, seedRunner, auditLog, NullLogger<DatabaseBootstrapper>.Instance);
        var ledgerSvc = new LedgerService(factory, NullLogger<LedgerService>.Instance);
        var accountSvc = new AccountService(factory, ledgerSvc, NullLogger<AccountService>.Instance);
        using var taskRunner = new BackgroundTaskRunner(NullLogger<BackgroundTaskRunner>.Instance);
        var importSvc = new StatementImportService(
            factory, ledgerSvc, auditLog, taskRunner, NullLogger<StatementImportService>.Instance);

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var bank = (await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "TCB Bank", AccountType.Asset, AccountSubType.Bank, "VND", true, 5_000_000))).Value!.Account;
        var exp = (await accountSvc.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Chi tiêu (VND)", AccountType.Expense, AccountSubType.Cash, "VND", false, 0))).Value!.Account;

        // CSV with TWO identical 50,000 VND coffees on the same day
        var csvPath = Path.Combine(_tempRoot, "two_coffees.csv");
        Directory.CreateDirectory(_tempRoot);
        await File.WriteAllTextAsync(csvPath, """
            Date,Description,Amount
            2026-04-15,HIGHLANDS COFFEE,-50000
            2026-04-15,HIGHLANDS COFFEE,-50000
            """);

        var mapping = new CsvColumnMapping(",", 0, 1, 2, 1, "utf-8", ".");
        var preview1 = await importSvc.PreviewCsvAsync(vaultId, csvPath, mapping, "VND", targetAccountId: bank.Id);
        Assert.True(preview1.IsSuccess);
        Assert.Equal(2, preview1.Value!.ValidRows);
        Assert.Equal(0, preview1.Value!.DuplicateRows);

        // Commit batch atomically
        var commit1 = await importSvc.CommitImportAsync(vaultId, bank.Id, exp.Id, preview1.Value);
        Assert.True(commit1.IsSuccess);
        Assert.Equal(2, commit1.Value!.ImportedRows);

        // Re-preview the exact same CSV -> BOTH rows must now be detected as duplicates!
        var preview2 = await importSvc.PreviewCsvAsync(vaultId, csvPath, mapping, "VND", targetAccountId: bank.Id);
        Assert.True(preview2.IsSuccess);
        Assert.Equal(0, preview2.Value!.ValidRows);
        Assert.Equal(2, preview2.Value!.DuplicateRows);

        // Rollback the entire batch -> both entries voided, and thanks to migration 0003 partial unique index, re-import works!
        var rollback = await importSvc.RollbackImportBatchAsync(vaultId, commit1.Value.BatchId);
        Assert.True(rollback.IsSuccess);
        Assert.Equal(2, rollback.Value);

        var preview3 = await importSvc.PreviewCsvAsync(vaultId, csvPath, mapping, "VND", targetAccountId: bank.Id);
        Assert.True(preview3.IsSuccess);
        Assert.Equal(2, preview3.Value!.ValidRows);
        var commit3 = await importSvc.CommitImportAsync(vaultId, bank.Id, exp.Id, preview3.Value);
        Assert.True(commit3.IsSuccess);
        Assert.Equal(2, commit3.Value!.ImportedRows);
    }

    [Fact]
    public async Task AppLockService_DeletingLockoutFile_DoesNotResetLockout()
    {
        const string vaultId = "lockout-tamper";
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        var secretStore = new DpapiSecretStorePort(paths, new SafePathValidator(), NullLogger<DpapiSecretStorePort>.Instance);
        using var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var crypto = new VaultCryptoService(paths, auditLog, NullLogger<VaultCryptoService>.Instance, VaultCryptoService.MinKdfIterations);
        var lockSvc1 = new AppLockService(secretStore, crypto, auditLog, paths, NullLogger<AppLockService>.Instance, AppLockService.MinIterations);

        Assert.True((await lockSvc1.SetPinAsync(vaultId, "482910")).IsSuccess);
        for (var i = 0; i < 5; i++)
        {
            _ = await lockSvc1.VerifyPinAndUnlockAsync(vaultId, "000000");
        }

        var lockedState = await lockSvc1.GetStateAsync(vaultId);
        Assert.True(lockedState.RemainingLockoutSeconds > 0);

        // Simulate attacker deleting pin.lockout.v1 secret file while leaving pin.v1 intact
        await secretStore.DeleteSecretAsync($"applock::{vaultId}", "pin.lockout.v1");

        // Fresh AppLockService instance (simulating app restart) must STILL enforce lockout from pin.v1!
        var lockSvc2 = new AppLockService(secretStore, crypto, auditLog, paths, NullLogger<AppLockService>.Instance, AppLockService.MinIterations);
        var afterTamper = await lockSvc2.VerifyPinAndUnlockAsync(vaultId, "482910");
        Assert.False(afterTamper.IsSuccess);
        Assert.Equal(ErrorCodes.CryptoLockedOut, afterTamper.Error?.Code);
    }

    private (
        SqliteConnectionFactory Factory,
        DatabaseBootstrapper Bootstrapper,
        AccountService AccountService,
        LedgerService LedgerService,
        FxRateService FxRateService,
        FinancialHealthService HealthService) CreateCoreServices()
    {
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        var correlation = new CorrelationContext();
        var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var migrationRunner = new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance);
        var seedRunner = new SeedRunner(factory, NullLogger<SeedRunner>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, correlation, factory, migrationRunner, seedRunner, auditLog, NullLogger<DatabaseBootstrapper>.Instance);
        var ledger = new LedgerService(factory, NullLogger<LedgerService>.Instance);
        var accounts = new AccountService(factory, ledger, NullLogger<AccountService>.Instance);
        var fx = new FxRateService(factory, NullLogger<FxRateService>.Instance);
        var health = new FinancialHealthService(factory, accounts, NullLogger<FinancialHealthService>.Instance);
        return (factory, bootstrapper, accounts, ledger, fx, health);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }
}
