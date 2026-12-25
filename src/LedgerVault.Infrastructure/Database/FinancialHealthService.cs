using System.Globalization;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class FinancialHealthService(
    ISqliteConnectionFactory connectionFactory,
    IAccountService accountService,
    ILogger<FinancialHealthService> logger) : IFinancialHealthService
{
    public async Task<Result<FinancialHealthSnapshot>> GetSnapshotAsync(
        string vaultId,
        int months = 6,
        CancellationToken ct = default)
    {
        _ = accountService;
        months = Math.Clamp(months, 3, 12);

        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<FinancialHealthSnapshot>.Fail(
                connResult.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connResult.Value;
        try
        {
            var baseCurrency = "VND";
            var baseExp = 0;
            await using (var metaCmd = conn.CreateCommand())
            {
                metaCmd.CommandText = "SELECT base_currency, base_currency_exponent FROM vault_metadata LIMIT 1;";
                await using var metaReader = await metaCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await metaReader.ReadAsync(ct).ConfigureAwait(false))
                {
                    baseCurrency = metaReader.GetString(0);
                    baseExp = metaReader.GetInt32(1);
                }
            }

            long totalAssets = 0;
            long liquidAssets = 0;
            long totalLiabilities = 0;

            // Compute Net Worth & Liquid Assets in vault base_currency (using base_amount_minor)
            // and include REVERSED entries so original + reversal = 0.
            await using (var balCmd = conn.CreateCommand())
            {
                balCmd.CommandText = """
                    SELECT a.type, a.is_liquid,
                           COALESCE(SUM(
                               CASE
                                   WHEN je.id IS NULL THEN 0
                                   WHEN a.type = 'ASSET' THEN
                                       CASE WHEN jl.direction = 'DEBIT' THEN jl.base_amount_minor ELSE -jl.base_amount_minor END
                                   ELSE
                                       CASE WHEN jl.direction = 'CREDIT' THEN jl.base_amount_minor ELSE -jl.base_amount_minor END
                               END
                           ), 0) AS base_bal
                    FROM accounts a
                    LEFT JOIN journal_lines jl ON jl.account_id = a.id
                    LEFT JOIN journal_entries je ON je.id = jl.entry_id AND je.status IN ('POSTED', 'RECONCILED', 'REVERSED')
                    WHERE a.is_archived = 0
                      AND a.id NOT LIKE 'sys-opening-equity-%'
                      AND a.type IN ('ASSET', 'LIABILITY')
                    GROUP BY a.id, a.type, a.is_liquid;
                    """;
                await using var br = await balCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await br.ReadAsync(ct).ConfigureAwait(false))
                {
                    var aType = br.GetString(0);
                    var isLiquid = br.GetInt32(1) != 0;
                    var baseBal = br.GetInt64(2);
                    if (string.Equals(aType, "ASSET", StringComparison.OrdinalIgnoreCase))
                    {
                        totalAssets += baseBal;
                        if (isLiquid)
                        {
                            liquidAssets += baseBal;
                        }
                    }
                    else
                    {
                        totalLiabilities += Math.Max(0L, baseBal);
                    }
                }
            }

            var netWorth = totalAssets - totalLiabilities;

            // Build month keys ending at current month
            var now = DateTime.UtcNow;
            var monthKeys = new List<string>(months);
            for (var i = months - 1; i >= 0; i--)
            {
                var dt = new DateTime(now.Year, now.Month, 1).AddMonths(-i);
                monthKeys.Add(dt.ToString("yyyy-MM", CultureInfo.InvariantCulture));
            }

            var incomeByMonth = monthKeys.ToDictionary(k => k, _ => 0L, StringComparer.Ordinal);
            var expenseByMonth = monthKeys.ToDictionary(k => k, _ => 0L, StringComparer.Ordinal);
            var essentialExpenseByMonth = monthKeys.ToDictionary(k => k, _ => 0L, StringComparer.Ordinal);
            var activeMonths = new HashSet<string>(StringComparer.Ordinal);

            await using (var flowCmd = conn.CreateCommand())
            {
                flowCmd.CommandText = """
                    SELECT substr(je.entry_date, 1, 7) AS m,
                           a.type,
                           jl.direction,
                           COALESCE(c.is_essential, 0) AS is_essential,
                           COALESCE(SUM(jl.base_amount_minor), 0)
                    FROM journal_lines jl
                    INNER JOIN journal_entries je ON je.id = jl.entry_id
                    INNER JOIN accounts a ON a.id = jl.account_id
                    LEFT JOIN categories c ON c.id = jl.category_id
                    WHERE je.status IN ('POSTED', 'RECONCILED', 'REVERSED')
                      AND je.entry_type NOT IN ('OPENING')
                      AND a.type IN ('INCOME', 'EXPENSE')
                      AND substr(je.entry_date, 1, 7) >= @minMonth
                    GROUP BY m, a.type, jl.direction, COALESCE(c.is_essential, 0);
                    """;
                flowCmd.Parameters.AddWithValue("@minMonth", monthKeys[0]);

                await using var reader = await flowCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    var m = reader.GetString(0);
                    var aType = reader.GetString(1);
                    var dir = reader.GetString(2);
                    var isEssential = reader.GetInt32(3) == 1;
                    var sum = reader.GetInt64(4);

                    if (!incomeByMonth.ContainsKey(m))
                    {
                        continue;
                    }

                    activeMonths.Add(m);
                    if (string.Equals(aType, "INCOME", StringComparison.OrdinalIgnoreCase))
                    {
                        incomeByMonth[m] += string.Equals(dir, "CREDIT", StringComparison.OrdinalIgnoreCase) ? sum : -sum;
                    }
                    else if (string.Equals(aType, "EXPENSE", StringComparison.OrdinalIgnoreCase))
                    {
                        var delta = string.Equals(dir, "DEBIT", StringComparison.OrdinalIgnoreCase) ? sum : -sum;
                        expenseByMonth[m] += delta;
                        if (isEssential)
                        {
                            essentialExpenseByMonth[m] += delta;
                        }
                    }
                }
            }

            // Reconstruct trailing Net Worth curve backwards from current Net Worth
            var series = new List<MonthlyCashflowSnapshot>(months);
            var runningNw = netWorth;
            var reverseList = new List<MonthlyCashflowSnapshot>(months);
            for (var i = monthKeys.Count - 1; i >= 0; i--)
            {
                var mk = monthKeys[i];
                var inc = Math.Max(0L, incomeByMonth[mk]);
                var exp = Math.Max(0L, expenseByMonth[mk]);
                var net = inc - exp;
                reverseList.Add(new MonthlyCashflowSnapshot(mk, inc, exp, net, runningNw));
                runningNw -= net;
            }
            reverseList.Reverse();
            series.AddRange(reverseList);

            var currentMonthKey = monthKeys[^1];
            var monthlyIncome = Math.Max(0L, incomeByMonth[currentMonthKey]);
            var monthlyExpense = Math.Max(0L, expenseByMonth[currentMonthKey]);

            var avgEssentialExpense = activeMonths.Count > 0
                ? activeMonths.Average(mk => (decimal)Math.Max(0L, essentialExpenseByMonth[mk]))
                : 0m;
            var avgMonthlyExpense = activeMonths.Count > 0
                ? series.Where(s => activeMonths.Contains(s.MonthKey)).Average(s => (decimal)s.ExpenseMinor)
                : 0m;
            var runwayDenominator = avgEssentialExpense > 0m ? avgEssentialExpense : avgMonthlyExpense;

            // Safe financial formulas (zero division guarded)
            var runwayMonths = runwayDenominator > 0m
                ? Math.Round(liquidAssets / runwayDenominator, 1, MidpointRounding.AwayFromZero)
                : (liquidAssets > 0 ? 99.9m : 0m);

            var savingsRate = monthlyIncome > 0
                ? Math.Round((monthlyIncome - monthlyExpense) * 100m / monthlyIncome, 1, MidpointRounding.AwayFromZero)
                : 0m;

            // Monthly debt obligation estimate from debt_profiles (converted to baseCurrency)
            var fxRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            await using (var fxCmd = conn.CreateCommand())
            {
                fxCmd.CommandText = "SELECT currency, exchange_rate_snapshot FROM journal_lines WHERE exchange_rate_snapshot != '1' ORDER BY rowid DESC;";
                await using var fr = await fxCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await fr.ReadAsync(ct).ConfigureAwait(false))
                {
                    var cur = fr.GetString(0);
                    if (!fxRates.ContainsKey(cur)
                        && decimal.TryParse(fr.GetString(1), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                        && parsed > 0m)
                    {
                        fxRates[cur] = parsed;
                    }
                }
            }

            long monthlyDebtMinPayment = 0;
            await using (var debtCmd = conn.CreateCommand())
            {
                debtCmd.CommandText = """
                    SELECT dp.minimum_payment_minor, a.currency
                    FROM debt_profiles dp
                    INNER JOIN accounts a ON a.id = dp.account_id
                    WHERE a.is_archived = 0;
                    """;
                await using var dr = await debtCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await dr.ReadAsync(ct).ConfigureAwait(false))
                {
                    var minPay = dr.GetInt64(0);
                    var cur = dr.GetString(1);
                    if (string.Equals(cur, baseCurrency, StringComparison.OrdinalIgnoreCase))
                    {
                        monthlyDebtMinPayment += minPay;
                    }
                    else if (fxRates.TryGetValue(cur, out var rate) && rate > 0m)
                    {
                        monthlyDebtMinPayment += (long)Math.Round(minPay * rate, 0, MidpointRounding.AwayFromZero);
                    }
                    else
                    {
                        var fallback = string.Equals(cur, "USD", StringComparison.OrdinalIgnoreCase) && string.Equals(baseCurrency, "VND", StringComparison.OrdinalIgnoreCase)
                            ? 250m
                            : 1m;
                        monthlyDebtMinPayment += (long)Math.Round(minPay * fallback, 0, MidpointRounding.AwayFromZero);
                    }
                }
            }

            var dtiPercent = monthlyIncome > 0
                ? Math.Round(monthlyDebtMinPayment * 100m / monthlyIncome, 1, MidpointRounding.AwayFromZero)
                : (monthlyDebtMinPayment > 0 ? 100m : 0m);

            // Action Rail items
            var actionItems = new List<ActionRailItem>();
            var unreconciledCount = 0;
            await using (var unrecCmd = conn.CreateCommand())
            {
                unrecCmd.CommandText = "SELECT COUNT(*) FROM journal_entries WHERE status = 'POSTED' AND entry_type != 'OPENING';";
                var obj = await unrecCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                unreconciledCount = obj is long c ? (int)c : 0;
            }
            if (unreconciledCount > 0)
            {
                actionItems.Add(new ActionRailItem(
                    "RECONCILE",
                    $"{unreconciledCount} unreconciled entries",
                    "Review and lock reconciled transactions in Ledger.",
                    "transactions",
                    "Info"));
            }

            // Upcoming recurring rules (next 7 days)
            var sevenDaysAhead = DateTime.UtcNow.AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            await using (var recCmd = conn.CreateCommand())
            {
                recCmd.CommandText = """
                    SELECT name, next_due_date
                    FROM recurring_rules
                    WHERE is_active = 1 AND next_due_date <= @cutoff
                    ORDER BY next_due_date ASC
                    LIMIT 3;
                    """;
                recCmd.Parameters.AddWithValue("@cutoff", sevenDaysAhead);
                await using var r = await recCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    actionItems.Add(new ActionRailItem(
                        "RECURRING",
                        r.GetString(0),
                        $"Due {r.GetString(1)}",
                        "recurring",
                        "Warning"));
                }
            }

            // Over-budget envelopes in current month
            await using (var budCmd = conn.CreateCommand())
            {
                budCmd.CommandText = """
                    SELECT c.name, be.allocated_minor + be.rollover_carry_minor AS budget_total,
                           COALESCE((
                               SELECT SUM(CASE WHEN jl.direction = 'DEBIT' THEN jl.base_amount_minor ELSE -jl.base_amount_minor END)
                               FROM journal_lines jl
                               INNER JOIN journal_entries je ON je.id = jl.entry_id
                               INNER JOIN accounts a ON a.id = jl.account_id
                               WHERE jl.category_id = be.category_id
                                 AND a.type = 'EXPENSE'
                                 AND je.status IN ('POSTED', 'RECONCILED', 'REVERSED')
                                 AND substr(je.entry_date, 1, 7) = be.month_key
                           ), 0) AS spent
                    FROM budget_envelopes be
                    INNER JOIN categories c ON c.id = be.category_id
                    WHERE be.month_key = @mk
                      AND (be.allocated_minor + be.rollover_carry_minor) > 0;
                    """;
                budCmd.Parameters.AddWithValue("@mk", currentMonthKey);
                await using var r = await budCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    var catName = r.GetString(0);
                    var totalBudget = r.GetInt64(1);
                    var spent = r.GetInt64(2);
                    if (spent * 100 >= totalBudget * 85)
                    {
                        var pct = Math.Round(spent * 100m / totalBudget, 0);
                        actionItems.Add(new ActionRailItem(
                            "BUDGET",
                            catName,
                            $"{pct}% of monthly envelope used",
                            "budgets",
                            spent > totalBudget ? "Danger" : "Warning"));
                    }
                }
            }

            return Result<FinancialHealthSnapshot>.Ok(new FinancialHealthSnapshot(
                BaseCurrency: baseCurrency,
                BaseCurrencyExponent: baseExp,
                NetWorthMinor: netWorth,
                TotalAssetsMinor: totalAssets,
                LiquidAssetsMinor: liquidAssets,
                TotalLiabilitiesMinor: totalLiabilities,
                MonthlyIncomeMinor: monthlyIncome,
                MonthlyExpenseMinor: monthlyExpense,
                RunwayMonths: runwayMonths,
                SavingsRatePercent: savingsRate,
                DebtToIncomePercent: dtiPercent,
                HasSufficientHistory: activeMonths.Count >= 3,
                HistoryMonthsCount: activeMonths.Count,
                UnreconciledEntriesCount: unreconciledCount,
                MonthlySeries: series,
                ActionItems: actionItems));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to compute FinancialHealthSnapshot for vault {VaultId}.", vaultId);
            return Result<FinancialHealthSnapshot>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    public async Task<Result<IReadOnlyList<long>>> GetAccountBalanceHistoryAsync(
        string vaultId,
        string accountId,
        int months = 6,
        CancellationToken ct = default)
    {
        months = Math.Clamp(months, 2, 12);
        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<IReadOnlyList<long>>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        try
        {
            var isDebitNormal = true;
            await using (var typeCmd = conn.CreateCommand())
            {
                typeCmd.CommandText = "SELECT type FROM accounts WHERE id = @id LIMIT 1;";
                typeCmd.Parameters.AddWithValue("@id", accountId);
                var t = await typeCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
                isDebitNormal = string.Equals(t, "ASSET", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t, "EXPENSE", StringComparison.OrdinalIgnoreCase);
            }

            var now = DateTime.UtcNow;
            var points = new List<long>(months);
            for (var i = months - 1; i >= 0; i--)
            {
                var monthEnd = new DateTime(now.Year, now.Month, 1).AddMonths(-i + 1).AddDays(-1);
                var cutoff = monthEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                await using var balCmd = conn.CreateCommand();
                balCmd.CommandText = """
                    SELECT
                        COALESCE(SUM(CASE WHEN jl.direction = 'DEBIT' THEN jl.amount_minor ELSE 0 END), 0),
                        COALESCE(SUM(CASE WHEN jl.direction = 'CREDIT' THEN jl.amount_minor ELSE 0 END), 0)
                    FROM journal_lines jl
                    INNER JOIN journal_entries je ON je.id = jl.entry_id
                    WHERE jl.account_id = @accId
                      AND je.status IN ('POSTED', 'RECONCILED', 'REVERSED')
                      AND je.entry_date <= @cutoff;
                    """;
                balCmd.Parameters.AddWithValue("@accId", accountId);
                balCmd.Parameters.AddWithValue("@cutoff", cutoff);

                await using var r = await balCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    var dr = r.GetInt64(0);
                    var cr = r.GetInt64(1);
                    points.Add(isDebitNormal ? dr - cr : cr - dr);
                }
                else
                {
                    points.Add(0L);
                }
            }

            return Result<IReadOnlyList<long>>.Ok(points);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to compute account balance history for {AccountId}.", accountId);
            return Result<IReadOnlyList<long>>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }
}
