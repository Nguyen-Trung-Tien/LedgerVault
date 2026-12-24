using LedgerVault.Application.Common;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Integration;

public sealed class LedgerTransactionAndLockingTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_int_ledger_{Guid.NewGuid():N}");

    [Fact]
    public async Task LedgerService_EnforcesAtomicTransaction_OptimisticLocking_ReconcileLock_AndReversal()
    {
        const string vaultId = "ledger-tx-test";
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

        var boot = await bootstrapper.BootstrapAsync(vaultId);
        Assert.True(boot.IsSuccess);

        // Seed 2 accounts for double-entry tests
        var connRes = await factory.OpenVaultConnectionAsync(vaultId);
        Assert.True(connRes.IsSuccess);
        await using (var conn = connRes.Value!)
        {
            await using var cmd = conn.CreateCommand();
            var now = DateTimeOffset.UtcNow.ToString("O");
            cmd.CommandText = """
                INSERT INTO accounts (id, name, type, sub_type, currency, currency_exponent, is_liquid, is_archived, version, created_at, updated_at)
                VALUES
                    ('acc-cash', 'Cash Wallet', 'ASSET', 'CASH', 'VND', 0, 1, 0, 1, @now, @now),
                    ('acc-bank', 'Bank Checking', 'ASSET', 'BANK', 'VND', 0, 1, 0, 1, @now, @now);
                """;
            cmd.Parameters.AddWithValue("@now", now);
            await cmd.ExecuteNonQueryAsync();
        }

        // 1. Split Transaction posts atomically with 3 lines (Σ Debit == Σ Credit)
        var splitReq = new PostJournalEntryRequest(
            VaultId: vaultId,
            EntryDate: "2026-12-22",
            Description: "ATM Withdrawal + Fee",
            EntryType: EntryType.Split,
            Lines:
            [
                new JournalLineInput("acc-cash", null, LineDirection.Debit, 1_000_000, "VND", 1_000_000, "1"),
                new JournalLineInput("acc-cash", null, LineDirection.Debit, 5_000, "VND", 5_000, "1"),
                new JournalLineInput("acc-bank", null, LineDirection.Credit, 1_005_000, "VND", 1_005_000, "1")
            ]);
        var posted = await ledger.PostJournalEntryAsync(splitReq);
        Assert.True(posted.IsSuccess);
        Assert.Equal(1, posted.Value!.Version);

        var lines = await ledger.GetEntryLinesAsync(vaultId, posted.Value.Id);
        Assert.True(lines.IsSuccess);
        Assert.Equal(3, lines.Value!.Count);

        // 2. Optimistic locking rejects stale version
        var staleUpdate = await ledger.UpdateJournalEntryAsync(
            new UpdateJournalEntryRequest(vaultId, posted.Value.Id, ExpectedVersion: 99, "2026-12-22", "Stale update"));
        Assert.False(staleUpdate.IsSuccess);
        Assert.Equal(ErrorCodes.ConflictOptimisticLock, staleUpdate.Error?.Code);

        // Valid update increments version to 2
        var updated = await ledger.UpdateJournalEntryAsync(
            new UpdateJournalEntryRequest(vaultId, posted.Value.Id, ExpectedVersion: 1, "2026-12-22", "Updated Desc"));
        Assert.True(updated.IsSuccess);
        Assert.Equal(2, updated.Value!.Version);

        // 3. Invalid FK in second line rolls back entire multi-table transaction
        var badFkReq = splitReq with
        {
            Lines =
            [
                new JournalLineInput("acc-cash", null, LineDirection.Debit, 100_000, "VND", 100_000, "1"),
                new JournalLineInput("acc-missing", null, LineDirection.Credit, 100_000, "VND", 100_000, "1")
            ]
        };
        var failedTx = await ledger.PostJournalEntryAsync(badFkReq);
        Assert.False(failedTx.IsSuccess);
        Assert.Equal(ErrorCodes.DbConstraintViolation, failedTx.Error?.Code);

        // 4. Reconcile locks entry against direct edits
        var reconciled = await ledger.ReconcileEntryAsync(vaultId, posted.Value.Id, expectedVersion: 2);
        Assert.True(reconciled.IsSuccess);
        Assert.Equal(EntryStatus.Reconciled, reconciled.Value!.Status);
        Assert.Equal(3, reconciled.Value.Version);

        var blockedEdit = await ledger.UpdateJournalEntryAsync(
            new UpdateJournalEntryRequest(vaultId, posted.Value.Id, ExpectedVersion: 3, "2026-12-22", "Cannot edit"));
        Assert.False(blockedEdit.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerReconciledLocked, blockedEdit.Error?.Code);

        // 5. Reversal creates inverse balanced entry & blocks double reversal
        var reversed = await ledger.ReverseEntryAsync(vaultId, posted.Value.Id, "2026-12-23", expectedVersion: 3);
        Assert.True(reversed.IsSuccess);
        Assert.Equal(EntryType.Reversal, reversed.Value!.EntryType);
        Assert.Equal(posted.Value.Id, reversed.Value.ReversedEntryId);

        // Regression C1: After reversing a +1,005,000 entry, both account balances must net to EXACTLY 0 (not double-subtracted!)
        var accountSvc = new AccountService(factory, ledger, NullLogger<AccountService>.Instance);
        var postReverseAccounts = await accountSvc.ListAccountsAsync(vaultId);
        Assert.True(postReverseAccounts.IsSuccess);
        Assert.Equal(0L, postReverseAccounts.Value!.Single(a => a.Account.Id == "acc-cash").CurrentBalanceMinor);
        Assert.Equal(0L, postReverseAccounts.Value!.Single(a => a.Account.Id == "acc-bank").CurrentBalanceMinor);

        var doubleReverse = await ledger.ReverseEntryAsync(vaultId, posted.Value.Id, "2026-12-23", expectedVersion: 4);
        Assert.False(doubleReverse.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerAlreadyReversed, doubleReverse.Error?.Code);

        // Voiding an already-reversed entry must be rejected to preserve audit state
        var voidAfterReverse = await ledger.VoidEntryAsync(vaultId, posted.Value.Id, expectedVersion: 4);
        Assert.False(voidAfterReverse.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerAlreadyReversed, voidAfterReverse.Error?.Code);

        // 6. Verify sensitive operations were appended to audit_logs
        var logs = await auditLog.GetRecentAsync(vaultId, 50);
        Assert.True(logs.IsSuccess);
        var eventCodes = logs.Value!.Select(l => l.EventCode).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(AuditEventCodes.EntryPosted, eventCodes);
        Assert.Contains(AuditEventCodes.EntryUpdated, eventCodes);
        Assert.Contains(AuditEventCodes.ReconcileLock, eventCodes);
        Assert.Contains(AuditEventCodes.EntryReversal, eventCodes);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
