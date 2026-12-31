using System.Globalization;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class BudgetService(
    ISqliteConnectionFactory connectionFactory,
    ICategoryService categoryService,
    ILogger<BudgetService> logger) : IBudgetService
{
    public async Task<Result<MonthBudgetOverview>> GetMonthOverviewAsync(
        string vaultId,
        string monthKey,
        CancellationToken ct = default)
    {
        if (!DateOnly.TryParseExact(monthKey + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart))
        {
            return Result<MonthBudgetOverview>.Fail(ErrorCodes.ValidationInvalidDate, ErrorI18nKeys.ValidationInvalidDate);
        }

        var catRes = await categoryService.ListCategoriesAsync(vaultId, CategoryKind.Expense, ct).ConfigureAwait(false);
        if (!catRes.IsSuccess || catRes.Value is null)
        {
            return Result<MonthBudgetOverview>.Fail(
                catRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<MonthBudgetOverview>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        try
        {
            var baseCurrency = "VND";
            await using (var metaCmd = conn.CreateCommand())
            {
                metaCmd.CommandText = "SELECT base_currency FROM vault_metadata LIMIT 1;";
                if (await metaCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string c)
                {
                    baseCurrency = c;
                }
            }

            var daysInMonth = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
            var today = DateOnly.FromDateTime(DateTime.Now);
            var currentMonthStart = new DateOnly(today.Year, today.Month, 1);
            var dayOfMonth = monthStart > currentMonthStart
                ? 0
                : (monthStart == currentMonthStart ? Math.Clamp(today.Day, 1, daysInMonth) : daysInMonth);

            var spentByCategory = new Dictionary<string, long>(StringComparer.Ordinal);
            await using (var spentCmd = conn.CreateCommand())
            {
                spentCmd.CommandText = """
                    SELECT jl.category_id,
                           COALESCE(SUM(CASE WHEN jl.direction = 'DEBIT' THEN jl.base_amount_minor ELSE -jl.base_amount_minor END), 0)
                    FROM journal_lines jl
                    INNER JOIN journal_entries je ON je.id = jl.entry_id
                    INNER JOIN accounts a ON a.id = jl.account_id
                    WHERE jl.category_id IS NOT NULL
                      AND a.type = 'EXPENSE'
                      AND je.status IN ('POSTED', 'RECONCILED', 'REVERSED')
                      AND substr(je.entry_date, 1, 7) = @mk
                    GROUP BY jl.category_id;
                    """;
                spentCmd.Parameters.AddWithValue("@mk", monthKey);
                await using var r = await spentCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    spentByCategory[r.GetString(0)] = r.GetInt64(1);
                }
            }

            var catMap = catRes.Value.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);
            var childrenByParent = catRes.Value
                .Where(c => !string.IsNullOrWhiteSpace(c.ParentId))
                .GroupBy(c => c.ParentId!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList(), StringComparer.Ordinal);

            var rawEnvelopes = new List<(string EnvId, string CatId, long Allocated, bool Rollover, long Carry)>();
            var allocatedIds = new HashSet<string>(StringComparer.Ordinal);

            await using (var envCmd = conn.CreateCommand())
            {
                envCmd.CommandText = """
                    SELECT id, category_id, allocated_minor, rollover_enabled, rollover_carry_minor
                    FROM budget_envelopes
                    WHERE month_key = @mk
                    ORDER BY allocated_minor DESC;
                    """;
                envCmd.Parameters.AddWithValue("@mk", monthKey);
                await using var r = await envCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    var catId = r.GetString(1);
                    allocatedIds.Add(catId);
                    rawEnvelopes.Add((r.GetString(0), catId, r.GetInt64(2), r.GetInt32(3) == 1, r.GetInt64(4)));
                }
            }

            long ResolveCategoryTreeSpend(string rootCatId)
            {
                var total = spentByCategory.GetValueOrDefault(rootCatId, 0L);
                var stack = new Stack<string>();
                if (childrenByParent.TryGetValue(rootCatId, out var directChildren))
                {
                    foreach (var child in directChildren) stack.Push(child);
                }

                var visited = new HashSet<string>(StringComparer.Ordinal) { rootCatId };
                while (stack.Count > 0)
                {
                    var cur = stack.Pop();
                    if (!visited.Add(cur)) continue;
                    // Skip child subtrees that have their own dedicated envelope to avoid double-counting
                    if (allocatedIds.Contains(cur)) continue;

                    total += spentByCategory.GetValueOrDefault(cur, 0L);
                    if (childrenByParent.TryGetValue(cur, out var grandChildren))
                    {
                        foreach (var gc in grandChildren) stack.Push(gc);
                    }
                }

                return total;
            }

            var envelopes = new List<BudgetEnvelopeStatus>(rawEnvelopes.Count);
            foreach (var (envId, catId, allocated, rollover, carry) in rawEnvelopes)
            {
                var effective = Math.Max(0L, allocated + carry);
                var spent = ResolveCategoryTreeSpend(catId);
                var remaining = effective - spent;
                var clampedSpentForBurn = Math.Max(0L, spent);
                var dailyBurn = dayOfMonth > 0
                    ? (long)Math.Round(clampedSpentForBurn / (decimal)dayOfMonth, MidpointRounding.AwayFromZero)
                    : 0L;
                var projected = dayOfMonth > 0 ? dailyBurn * daysInMonth : 0L;
                var pct = effective > 0
                    ? Math.Round(clampedSpentForBurn * 100m / effective, 1, MidpointRounding.AwayFromZero)
                    : (clampedSpentForBurn > 0 ? 100m : 0m);
                var alert = pct >= 100m ? "OverBudget" : pct >= 80m ? "Warning" : "Normal";

                envelopes.Add(new BudgetEnvelopeStatus(
                    EnvelopeId: envId,
                    MonthKey: monthKey,
                    CategoryId: catId,
                    CategoryName: catMap.GetValueOrDefault(catId, catId),
                    AllocatedMinor: allocated,
                    RolloverEnabled: rollover,
                    RolloverCarryMinor: carry,
                    EffectiveBudgetMinor: effective,
                    SpentMinor: spent,
                    RemainingMinor: remaining,
                    DailyBurnRateMinor: dailyBurn,
                    ProjectedMonthEndMinor: projected,
                    UsagePercent: pct,
                    AlertLevel: alert));
            }

            var unallocated = catRes.Value.Where(c => !allocatedIds.Contains(c.Id)).ToList();
            var totalAlloc = envelopes.Sum(e => e.EffectiveBudgetMinor);
            var totalSpent = envelopes.Sum(e => e.SpentMinor);

            return Result<MonthBudgetOverview>.Ok(new MonthBudgetOverview(
                MonthKey: monthKey,
                BaseCurrency: baseCurrency,
                TotalAllocatedMinor: totalAlloc,
                TotalSpentMinor: totalSpent,
                TotalRemainingMinor: totalAlloc - totalSpent,
                DayOfMonth: dayOfMonth,
                DaysInMonth: daysInMonth,
                Envelopes: envelopes,
                UnallocatedCategories: unallocated));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load budget overview for {MonthKey}.", monthKey);
            return Result<MonthBudgetOverview>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    public async Task<Result<Unit>> UpsertEnvelopeAsync(
        string vaultId,
        string monthKey,
        string categoryId,
        long allocatedMinor,
        bool rolloverEnabled,
        CancellationToken ct = default)
    {
        if (allocatedMinor < 0 || string.IsNullOrWhiteSpace(categoryId))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationInvalidAmount, ErrorI18nKeys.ValidationInvalidAmount);
        }

        if (!DateOnly.TryParseExact(monthKey + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationInvalidDate, ErrorI18nKeys.ValidationInvalidDate);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Unit>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO budget_envelopes (id, month_key, category_id, allocated_minor, rollover_enabled, rollover_carry_minor, version)
                VALUES (@id, @mk, @catId, @alloc, @roll, 0, 1)
                ON CONFLICT(month_key, category_id) DO UPDATE SET
                    allocated_minor = excluded.allocated_minor,
                    rollover_enabled = excluded.rollover_enabled,
                    version = budget_envelopes.version + 1;
                """;
            cmd.Parameters.AddWithValue("@id", $"bud_{Guid.NewGuid():N}");
            cmd.Parameters.AddWithValue("@mk", monthKey);
            cmd.Parameters.AddWithValue("@catId", categoryId);
            cmd.Parameters.AddWithValue("@alloc", allocatedMinor);
            cmd.Parameters.AddWithValue("@roll", rolloverEnabled ? 1 : 0);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<int>> RolloverMonthAsync(
        string vaultId,
        string fromMonthKey,
        CancellationToken ct = default)
    {
        if (!DateOnly.TryParseExact(fromMonthKey + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
        {
            return Result<int>.Fail(ErrorCodes.ValidationInvalidDate, ErrorI18nKeys.ValidationInvalidDate);
        }

        var overviewRes = await GetMonthOverviewAsync(vaultId, fromMonthKey, ct).ConfigureAwait(false);
        if (!overviewRes.IsSuccess || overviewRes.Value is null)
        {
            return Result<int>.Fail(
                overviewRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        var nextMonthKey = start.AddMonths(1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var rolled = 0;

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<int>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            foreach (var env in overviewRes.Value.Envelopes.Where(e => e.RolloverEnabled))
            {
                var carry = Math.Max(0L, env.RemainingMinor);
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO budget_envelopes (id, month_key, category_id, allocated_minor, rollover_enabled, rollover_carry_minor, version)
                    VALUES (@id, @mk, @catId, @alloc, 1, @carry, 1)
                    ON CONFLICT(month_key, category_id) DO UPDATE SET
                        rollover_carry_minor = excluded.rollover_carry_minor,
                        version = budget_envelopes.version + 1;
                    """;
                cmd.Parameters.AddWithValue("@id", $"bud_{Guid.NewGuid():N}");
                cmd.Parameters.AddWithValue("@mk", nextMonthKey);
                cmd.Parameters.AddWithValue("@catId", env.CategoryId);
                cmd.Parameters.AddWithValue("@alloc", env.AllocatedMinor);
                cmd.Parameters.AddWithValue("@carry", carry);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                rolled++;
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return Result<int>.Ok(rolled);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteEnvelopeAsync(
        string vaultId,
        string envelopeId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(envelopeId))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Unit>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM budget_envelopes WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", envelopeId);
            var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return rows > 0
                ? Result<Unit>.Ok(Unit.Value)
                : Result<Unit>.Fail(ErrorCodes.IoFileNotFound, ErrorI18nKeys.IoFileNotFound);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }
}
