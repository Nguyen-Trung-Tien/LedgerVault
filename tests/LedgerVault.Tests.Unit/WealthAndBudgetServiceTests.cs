using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Import;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class Slices4To10Tests
{
    [Fact]
    public void AutoRule_ReDoS_Enforces100msTimeout()
    {
        var evilRule = new AutoRule(
            "r1", "Evil", 1, MatchField.Description, MatchOperator.Regex,
            "(a+)+$", "cat1", null, true);

        var evilInput = new string('a', 35) + "!";
        var res = StatementImportService.EvaluateRule(evilRule, evilInput, 1000);

        Assert.False(res.IsSuccess);
        Assert.Equal(ErrorCodes.ImportRegexTimeout, res.Error?.Code);
    }

    [Fact]
    public void AutoRule_ContainsAndRange_MatchAccurately()
    {
        var containsRule = new AutoRule("r1", "Coffee", 1, MatchField.Description, MatchOperator.Contains, "HIGHLANDS", "cat_food", null, true);
        Assert.True(StatementImportService.EvaluateRule(containsRule, "POS HIGHLANDS COFFEE HCMC", 55_000).Value);

        var rangeRule = new AutoRule("r2", "Mid", 2, MatchField.Amount, MatchOperator.Range, "50000-100000", "cat_food", null, true);
        Assert.True(StatementImportService.EvaluateRule(rangeRule, "Lunch", 75_000).Value);
        Assert.False(StatementImportService.EvaluateRule(rangeRule, "Lunch", 120_000).Value);
    }

    [Fact]
    public void DebtPayoff_AvalancheSavesInterestComparedToSnowball()
    {
        var debts = new List<DebtItemOverview>
        {
            new("a1", "Small Low APR", AccountSubType.Loan, "VND", 5_000_000, 0, 0, 15, 25, "2026-01-15", "2026-01-25", 6m, 500_000, 12, 0),
            new("a2", "Big High APR Card", AccountSubType.CreditCard, "VND", 20_000_000, 30_000_000, 10_000_000, 20, 5, "2026-01-20", "2026-02-05", 28m, 1_000_000, 0, 0)
        };

        var cmp = DebtService.SimulatePayoffComparison(debts, extraMonthlyMinor: 2_000_000);

        Assert.True(cmp.Avalanche.TotalInterestMinor <= cmp.Snowball.TotalInterestMinor);
        Assert.True(cmp.InterestSavedByAvalancheMinor >= 0);
        Assert.True(cmp.Avalanche.MonthsToPayoff > 0);
    }

    [Fact]
    public void DebtService_ShortMonthClamping_Feb28HandledSafely()
    {
        var nextDate = DebtService.ResolveNextMonthlyDate(new DateOnly(2026, 2, 1), 31);
        Assert.Equal("2026-02-28", nextDate);
    }

    [Fact]
    public void RecurringService_MonthlyClamp_Jan31ToFeb28()
    {
        var rule = new RecurringRule("rec1", "Rent", RecurringFrequency.Monthly, 1, 31, "2026-01-31", 3, "{}", true, 1);
        var next = RecurringService.ComputeNextDueDate(rule);
        Assert.Equal("2026-02-28", next);
    }

    [Fact]
    public void AssetService_SavingsMaturityInterest_UsesExactDecimal()
    {
        var svc = new AssetService(null!, null!, NullLogger<AssetService>.Instance);
        // 100,000,000 VND @ 6% for 365 days = 6,000,000 VND exactly
        var interest = svc.CalculateSavingsMaturityInterest(100_000_000, 6m, 365);
        Assert.Equal(6_000_000, interest);
    }

    [Fact]
    public async Task DeleteEnvelopeDebtProfileAndValuations_RemoveOnlyTargetRows()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"lv-del-test-{Guid.NewGuid():N}.db");
        try
        {
            await using (var init = new SqliteConnection($"Data Source={dbPath}"))
            {
                await init.OpenAsync();
                await using var cmd = init.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE budget_envelopes (id TEXT PRIMARY KEY, month_key TEXT, category_id TEXT, allocated_minor INTEGER, rollover_enabled INTEGER, rollover_carry_minor INTEGER, version INTEGER);
                    INSERT INTO budget_envelopes VALUES ('bud_1', '2026-12', 'cat_1', 1000, 0, 0, 1);
                    INSERT INTO budget_envelopes VALUES ('bud_2', '2026-12', 'cat_2', 2000, 0, 0, 1);
                    CREATE TABLE debt_profiles (account_id TEXT PRIMARY KEY, credit_limit_minor INTEGER, statement_day INTEGER, due_day INTEGER, annual_interest_rate_text TEXT, minimum_payment_minor INTEGER, total_installments INTEGER, paid_installments INTEGER, maturity_date TEXT);
                    INSERT INTO debt_profiles VALUES ('acc_1', 10000, 20, 5, '18', 500, 0, 0, NULL);
                    INSERT INTO debt_profiles VALUES ('acc_2', 20000, 20, 5, '20', 1000, 0, 0, NULL);
                    CREATE TABLE asset_valuations (id TEXT PRIMARY KEY, account_id TEXT, valuation_date TEXT, quantity_text TEXT, unit_price_minor INTEGER, total_value_minor INTEGER, source TEXT);
                    INSERT INTO asset_valuations VALUES ('val_1', 'asset_1', '2026-12-01', '1', 1000, 1000, 'MANUAL');
                    INSERT INTO asset_valuations VALUES ('val_2', 'asset_2', '2026-12-01', '1', 2000, 2000, 'MANUAL');
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var factory = new TestConnectionFactory(dbPath);
            var budgetSvc = new BudgetService(factory, null!, NullLogger<BudgetService>.Instance);
            var debtSvc = new DebtService(factory, null!, NullLogger<DebtService>.Instance);
            var assetSvc = new AssetService(factory, null!, NullLogger<AssetService>.Instance);

            Assert.True((await budgetSvc.DeleteEnvelopeAsync("default", "bud_1")).IsSuccess);
            Assert.False((await budgetSvc.DeleteEnvelopeAsync("default", "missing")).IsSuccess);
            Assert.True((await debtSvc.DeleteDebtProfileAsync("default", "acc_1")).IsSuccess);
            Assert.True((await assetSvc.DeleteValuationsAsync("default", "asset_1")).IsSuccess);

            await using var verify = new SqliteConnection($"Data Source={dbPath}");
            await verify.OpenAsync();
            Assert.Equal(1L, await CountAsync(verify, "budget_envelopes"));
            Assert.Equal(1L, await CountAsync(verify, "debt_profiles"));
            Assert.Equal(1L, await CountAsync(verify, "asset_valuations"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }
        }
    }

    private static async Task<long> CountAsync(SqliteConnection conn, string table)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table};";
        return (long)(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    private sealed class TestConnectionFactory(string dbPath) : ISqliteConnectionFactory
    {
        public SemaphoreSlim WriteGate { get; } = new(1, 1);

        public async Task<Result<SqliteConnection>> OpenVaultConnectionAsync(string vaultId, CancellationToken ct = default)
        {
            var conn = new SqliteConnection($"Data Source={dbPath}");
            await conn.OpenAsync(ct);
            return Result<SqliteConnection>.Ok(conn);
        }
    }
}
