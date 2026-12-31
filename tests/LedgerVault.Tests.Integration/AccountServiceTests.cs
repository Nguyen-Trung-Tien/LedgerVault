using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Integration;

public sealed class AccountServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_int_accounts_{Guid.NewGuid():N}");

    [Fact]
    public async Task AccountService_CreateWithOpeningBalance_UpdateOptimisticLock_AndArchiveFilter()
    {
        const string vaultId = "accounts-slice2-test";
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
        var ledger = new LedgerService(factory, NullLogger<LedgerService>.Instance);
        var accounts = new AccountService(factory, ledger, NullLogger<AccountService>.Instance);

        var boot = await bootstrapper.BootstrapAsync(vaultId);
        Assert.True(boot.IsSuccess);

        // 1. Asset with zero opening balance
        var emptyCash = await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Petty Cash", AccountType.Asset, AccountSubType.Cash, "VND", IsLiquid: true, OpeningBalanceMinor: 0));
        Assert.True(emptyCash.IsSuccess);
        Assert.Equal(0L, emptyCash.Value!.CurrentBalanceMinor);

        // 2. Asset with 5,000,000 VND opening balance (posts balanced OPENING entry)
        var bankRes = await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "VCB Checking", AccountType.Asset, AccountSubType.Bank, "VND", IsLiquid: true, OpeningBalanceMinor: 5_000_000));
        Assert.True(bankRes.IsSuccess);
        Assert.Equal(5_000_000L, bankRes.Value!.CurrentBalanceMinor);

        // 3. Liability (Credit Card) with 2,000,000 VND opening balance
        var cardRes = await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Visa Signature", AccountType.Liability, AccountSubType.CreditCard, "VND", IsLiquid: false, OpeningBalanceMinor: 2_000_000));
        Assert.True(cardRes.IsSuccess);
        Assert.Equal(2_000_000L, cardRes.Value!.CurrentBalanceMinor);

        // 4. Duplicate active name rejected
        var dupRes = await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "vcb checking", AccountType.Asset, AccountSubType.Bank, "VND"));
        Assert.False(dupRes.IsSuccess);
        Assert.Equal(ErrorCodes.ConflictDuplicateName, dupRes.Error?.Code);

        // 5. List computes exact SQLite balances & hides system equity account
        var listRes = await accounts.ListAccountsAsync(vaultId, includeArchived: false);
        Assert.True(listRes.IsSuccess);
        Assert.Equal(3, listRes.Value!.Count);
        Assert.Equal(5_000_000L, listRes.Value.Single(x => x.Account.Id == bankRes.Value.Account.Id).CurrentBalanceMinor);
        Assert.Equal(2_000_000L, listRes.Value.Single(x => x.Account.Id == cardRes.Value.Account.Id).CurrentBalanceMinor);

        // 6. Update succeeds with matching version & fails on stale version
        var updateOk = await accounts.UpdateAccountAsync(new UpdateAccountRequest(
            vaultId, emptyCash.Value.Account.Id, "Daily Cash", AccountSubType.Cash, IsLiquid: true, ExpectedVersion: 1));
        Assert.True(updateOk.IsSuccess);
        Assert.Equal(2, updateOk.Value!.Account.Version);

        var updateStale = await accounts.UpdateAccountAsync(new UpdateAccountRequest(
            vaultId, emptyCash.Value.Account.Id, "Stale Name", AccountSubType.Cash, IsLiquid: true, ExpectedVersion: 1));
        Assert.False(updateStale.IsSuccess);
        Assert.Equal(ErrorCodes.ConflictOptimisticLock, updateStale.Error?.Code);

        // 7. Archive hides from default list and shows when includeArchived=true
        var archiveRes = await accounts.SetArchivedAsync(vaultId, emptyCash.Value.Account.Id, isArchived: true, expectedVersion: 2);
        Assert.True(archiveRes.IsSuccess);
        Assert.True(archiveRes.Value!.IsArchived);

        var activeList = await accounts.ListAccountsAsync(vaultId, includeArchived: false);
        Assert.Equal(2, activeList.Value!.Count);

        var allList = await accounts.ListAccountsAsync(vaultId, includeArchived: true);
        Assert.Equal(3, allList.Value!.Count);

        // 8. Delete blocked for account with real journal entries (PRD M1: Archive only, no Force-Delete)
        var expenseAcc = await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Groceries", AccountType.Expense, AccountSubType.Cash, "VND"));
        Assert.True(expenseAcc.IsSuccess);
        Assert.True((await ledger.PostJournalEntryAsync(new LedgerVault.Application.Validation.PostJournalEntryRequest(
            vaultId, "2026-12-15", "Real purchase", EntryType.Standard,
            [
                new(expenseAcc.Value!.Account.Id, null, LineDirection.Debit, 100_000, "VND", 100_000, "1", "Food"),
                new(bankRes.Value.Account.Id, null, LineDirection.Credit, 100_000, "VND", 100_000, "1", "Food")
            ]))).IsSuccess);

        var blockedDel = await accounts.DeleteAccountAsync(vaultId, bankRes.Value.Account.Id, bankRes.Value.Account.Version);
        Assert.False(blockedDel.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerAccountHasEntries, blockedDel.Error?.Code);

        var blockedArchive = await accounts.SetArchivedAsync(vaultId, bankRes.Value.Account.Id, isArchived: true, expectedVersion: bankRes.Value.Account.Version);
        Assert.False(blockedArchive.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerAccountNonZeroBalance, blockedArchive.Error?.Code);

        // Zero out remaining balance (4,900,000 VND) before archiving so Net Worth stays accurate
        var drainTarget = await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Settlement Wallet", AccountType.Asset, AccountSubType.Cash, "VND"));
        Assert.True(drainTarget.IsSuccess);
        Assert.True((await ledger.PostJournalEntryAsync(new LedgerVault.Application.Validation.PostJournalEntryRequest(
            vaultId, "2026-12-16", "Zero out bank before archive", EntryType.Transfer,
            [
                new(drainTarget.Value!.Account.Id, null, LineDirection.Debit, 4_900_000, "VND", 4_900_000, "1", "Drain"),
                new(bankRes.Value.Account.Id, null, LineDirection.Credit, 4_900_000, "VND", 4_900_000, "1", "Drain")
            ]))).IsSuccess);

        var archiveBank = await accounts.SetArchivedAsync(vaultId, bankRes.Value.Account.Id, isArchived: true, expectedVersion: bankRes.Value.Account.Version);
        Assert.True(archiveBank.IsSuccess);
        Assert.True(archiveBank.Value!.IsArchived);

        var afterArchiveList = await accounts.ListAccountsAsync(vaultId, includeArchived: false);
        Assert.DoesNotContain(afterArchiveList.Value!, a => a.Account.Id == bankRes.Value.Account.Id);
        Assert.Equal(2_000_000L, afterArchiveList.Value!.Single(x => x.Account.Id == cardRes.Value.Account.Id).CurrentBalanceMinor);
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
            // Ignore transient test cleanup lock.
        }
    }
}
