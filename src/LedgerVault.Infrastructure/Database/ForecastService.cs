using System.Globalization;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class ForecastService(
    ISqliteConnectionFactory connectionFactory,
    IFinancialHealthService financialHealthService,
    IRecurringService recurringService,
    ILogger<ForecastService> logger) : IForecastService
{
    public async Task<Result<IReadOnlyList<ForecastScenarioSummary>>> ListScenariosAsync(
        string vaultId,
        CancellationToken ct = default)
    {
        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<IReadOnlyList<ForecastScenarioSummary>>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _ = await EnsureBaselineScenarioAsync(conn, ct).ConfigureAwait(false);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }

        var list = new List<ForecastScenarioSummary>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, horizon_months, safety_buffer_minor, is_baseline, updated_at
            FROM forecast_scenarios
            ORDER BY is_baseline DESC, updated_at DESC;
            """;
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new ForecastScenarioSummary(
                r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt64(3), r.GetInt32(4) == 1, r.GetString(5)));
        }

        return Result<IReadOnlyList<ForecastScenarioSummary>>.Ok(list);
    }

    public async Task<Result<ForecastScenarioSummary>> CreateScenarioAsync(
        string vaultId,
        string name,
        int horizonMonths = 6,
        long safetyBufferMinor = 0,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<ForecastScenarioSummary>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        var boundedHorizon = horizonMonths is 3 or 6 or 12 ? horizonMonths : 6;
        var safeBuf = Math.Max(0L, safetyBufferMinor);

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<ForecastScenarioSummary>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            var id = $"scn_{Guid.NewGuid():N}";
            var now = DateTimeOffset.UtcNow.ToString("O");
            var trimmed = name.Trim();

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO forecast_scenarios (id, name, horizon_months, safety_buffer_minor, is_baseline, updated_at)
                VALUES (@id, @name, @horizon, @buf, 0, @now);
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", trimmed);
            cmd.Parameters.AddWithValue("@horizon", boundedHorizon);
            cmd.Parameters.AddWithValue("@buf", safeBuf);
            cmd.Parameters.AddWithValue("@now", now);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<ForecastScenarioSummary>.Ok(new ForecastScenarioSummary(id, trimmed, boundedHorizon, safeBuf, false, now));
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteScenarioAsync(
        string vaultId,
        string scenarioId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(scenarioId))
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
            cmd.CommandText = "DELETE FROM forecast_scenarios WHERE id = @id AND is_baseline = 0;";
            cmd.Parameters.AddWithValue("@id", scenarioId);
            var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return rows > 0
                ? Result<Unit>.Ok(Unit.Value)
                : Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<ForecastSimulationResult>> SimulateAsync(
        string vaultId,
        int horizonMonths = 6,
        long safetyBufferMinor = 0,
        IReadOnlySet<string>? disabledItemIds = null,
        CancellationToken ct = default,
        string? scenarioId = null)
    {
        horizonMonths = horizonMonths is 3 or 6 or 12 ? horizonMonths : 6;

        var healthRes = await financialHealthService.GetSnapshotAsync(vaultId, 6, ct).ConfigureAwait(false);
        if (!healthRes.IsSuccess || healthRes.Value is null)
        {
            return Result<ForecastSimulationResult>.Fail(
                healthRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        var recRes = await recurringService.GetSummaryAsync(vaultId, ct).ConfigureAwait(false);
        var baselineMonthlyRecurring = recRes.IsSuccess && recRes.Value is not null ? recRes.Value.AnnualizedMonthlyMinor : 0L;

        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<ForecastSimulationResult>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        try
        {
            string resolvedScenarioId;
            if (string.IsNullOrWhiteSpace(scenarioId))
            {
                await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    resolvedScenarioId = await EnsureBaselineScenarioAsync(conn, ct).ConfigureAwait(false);
                }
                finally
                {
                    connectionFactory.WriteGate.Release();
                }
            }
            else
            {
                resolvedScenarioId = scenarioId;
            }
            var scenarioName = "Baseline";
            await using (var nameCmd = conn.CreateCommand())
            {
                nameCmd.CommandText = "SELECT name FROM forecast_scenarios WHERE id = @sid LIMIT 1;";
                nameCmd.Parameters.AddWithValue("@sid", resolvedScenarioId);
                if (await nameCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string sn)
                {
                    scenarioName = sn;
                }
            }

            var items = new List<ScenarioItem>();

            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT id, scenario_id, name, kind, amount_minor, start_month, duration_months
                    FROM scenario_items
                    WHERE scenario_id = @sid
                    ORDER BY start_month ASC, name ASC;
                    """;
                cmd.Parameters.AddWithValue("@sid", resolvedScenarioId);
                await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    var kind = Enum.TryParse<ScenarioItemKind>(r.GetString(3), true, out var k) ? k : ScenarioItemKind.Expense;
                    items.Add(new ScenarioItem(
                        r.GetString(0), r.GetString(1), r.GetString(2), kind,
                        r.GetInt64(4), r.GetString(5), r.GetInt32(6)));
                }
            }

            var h = healthRes.Value;
            var fxRates = await FxRateService.LoadLatestRatesMapAsync(conn, null, h.BaseCurrency, ct).ConfigureAwait(false);

            // Load active savings maturities mapped by yyyy-MM -> expected liquid cash inflow in base currency
            var savingsInflowByMonth = new Dictionary<string, long>(StringComparer.Ordinal);
            await using (var savCmd = conn.CreateCommand())
            {
                savCmd.CommandText = """
                    SELECT sp.principal_minor, sp.annual_rate_text, sp.start_date, sp.maturity_date, sp.rollover_mode, a.currency
                    FROM savings_profiles sp
                    INNER JOIN accounts a ON a.id = sp.account_id
                    WHERE sp.status = 'ACTIVE'
                      AND sp.maturity_date IS NOT NULL
                      AND a.is_archived = 0;
                    """;
                await using var sr = await savCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await sr.ReadAsync(ct).ConfigureAwait(false))
                {
                    var principal = sr.GetInt64(0);
                    var rate = decimal.TryParse(sr.GetString(1), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedRate) ? parsedRate : 0m;
                    var startStr = sr.GetString(2);
                    var matStr = sr.GetString(3);
                    var rolloverMode = sr.GetString(4);
                    var cur = sr.GetString(5);

                    if (!DateOnly.TryParseExact(startStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sd)
                        || !DateOnly.TryParseExact(matStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var md))
                    {
                        continue;
                    }

                    var termDays = Math.Max(0, md.DayNumber - sd.DayNumber);
                    var interest = AssetService.ComputeSavingsMaturityInterest(principal, rate, termDays);
                    long liquidInflowNative = rolloverMode.ToUpperInvariant() switch
                    {
                        "NONE" => principal + interest,
                        "PRINCIPAL_ONLY" => interest,
                        _ => 0L
                    };
                    if (liquidInflowNative <= 0) continue;

                    var fx = fxRates.TryGetValue(cur, out var r) && r > 0m
                        ? r
                        : LedgerVault.Domain.Primitives.CurrencyConverter.GetDefaultMajorRate(cur, h.BaseCurrency);
                    var inflowBase = LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(liquidInflowNative, cur, h.BaseCurrency, fx);
                    var matMk = md.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                    savingsInflowByMonth[matMk] = savingsInflowByMonth.GetValueOrDefault(matMk, 0L) + inflowBase;
                }
            }

            // Use trailing completed months average for baseline so early-month days (1–5) don't project 0 income.
            var nowLocal = DateTime.Now;
            var currentMk = nowLocal.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            var completedMonths = h.MonthlySeries
                .Where(p => !string.Equals(p.MonthKey, currentMk, StringComparison.Ordinal) && (p.IncomeMinor > 0 || p.ExpenseMinor > 0))
                .ToList();

            var baselineMonthlyIncome = completedMonths.Count > 0
                ? (long)Math.Round(completedMonths.Average(p => (decimal)p.IncomeMinor), 0, MidpointRounding.AwayFromZero)
                : h.MonthlyIncomeMinor;
            var historicalAvgExpense = completedMonths.Count > 0
                ? (long)Math.Round(completedMonths.Average(p => (decimal)p.ExpenseMinor), 0, MidpointRounding.AwayFromZero)
                : h.MonthlyExpenseMinor;
            var baselineMonthlyExpense = Math.Max(historicalAvgExpense, baselineMonthlyRecurring);

            var startMonthDate = new DateOnly(nowLocal.Year, nowLocal.Month, 1);
            var runningBalance = h.LiquidAssetsMinor;
            var months = new List<ForecastMonthPoint>(horizonMonths);
            var negCount = 0;
            var belowBufCount = 0;

            for (var m = 0; m < horizonMonths; m++)
            {
                var curDate = startMonthDate.AddMonths(m);
                var monthKey = curDate.ToString("yyyy-MM", CultureInfo.InvariantCulture);

                long whatIfNet = 0;
                foreach (var item in items)
                {
                    if (disabledItemIds is not null && disabledItemIds.Contains(item.Id))
                    {
                        continue;
                    }

                    if (!DateOnly.TryParseExact(item.StartMonth + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var itemStart))
                    {
                        continue;
                    }

                    var itemEndExclusive = itemStart.AddMonths(Math.Max(1, item.DurationMonths));
                    if (curDate >= itemStart && curDate < itemEndExclusive)
                    {
                        whatIfNet += item.Kind == ScenarioItemKind.Income ? item.AmountMinor : -item.AmountMinor;
                    }
                }

                // Month 0: LiquidAssetsMinor already reflects posted cashflows so far this month — only add remaining projected flow
                var expectedIncome = (m == 0
                    ? Math.Max(0L, baselineMonthlyIncome - h.MonthlyIncomeMinor)
                    : baselineMonthlyIncome) + savingsInflowByMonth.GetValueOrDefault(monthKey, 0L);
                var expectedExpense = m == 0
                    ? Math.Max(0L, baselineMonthlyExpense - h.MonthlyExpenseMinor)
                    : baselineMonthlyExpense;

                var startBal = runningBalance;
                var endBal = startBal + expectedIncome - expectedExpense + whatIfNet;
                var isNeg = endBal < 0;
                var isBelow = endBal < safetyBufferMinor;
                if (isNeg) negCount++;
                if (isBelow) belowBufCount++;

                months.Add(new ForecastMonthPoint(
                    MonthKey: monthKey,
                    StartingBalanceMinor: startBal,
                    ExpectedIncomeMinor: expectedIncome,
                    ExpectedExpenseMinor: expectedExpense,
                    WhatIfNetMinor: whatIfNet,
                    EndingBalanceMinor: endBal,
                    IsNegative: isNeg,
                    IsBelowSafetyBuffer: isBelow));

                runningBalance = endBal;
            }

            return Result<ForecastSimulationResult>.Ok(new ForecastSimulationResult(
                ScenarioId: resolvedScenarioId,
                ScenarioName: scenarioName,
                BaseCurrency: h.BaseCurrency,
                HorizonMonths: horizonMonths,
                SafetyBufferMinor: safetyBufferMinor,
                CurrentLiquidMinor: h.LiquidAssetsMinor,
                NegativeMonthsCount: negCount,
                BelowBufferMonthsCount: belowBufCount,
                Items: items,
                Months: months));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Forecast simulation failed.");
            return Result<ForecastSimulationResult>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    public async Task<Result<ScenarioItem>> AddScenarioItemAsync(
        string vaultId,
        string name,
        ScenarioItemKind kind,
        long amountMinor,
        string startMonth,
        int durationMonths,
        CancellationToken ct = default,
        string? scenarioId = null)
    {
        if (string.IsNullOrWhiteSpace(name) || amountMinor <= 0)
        {
            return Result<ScenarioItem>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (!DateOnly.TryParseExact(startMonth + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            return Result<ScenarioItem>.Fail(ErrorCodes.ValidationInvalidDate, ErrorI18nKeys.ValidationInvalidDate);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<ScenarioItem>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            var targetScenarioId = string.IsNullOrWhiteSpace(scenarioId)
                ? await EnsureBaselineScenarioAsync(conn, ct).ConfigureAwait(false)
                : scenarioId;
            var id = $"sci_{Guid.NewGuid():N}";
            var dur = Math.Max(1, durationMonths);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO scenario_items (id, scenario_id, name, kind, amount_minor, start_month, duration_months)
                VALUES (@id, @sid, @name, @kind, @amt, @start, @dur);
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@sid", targetScenarioId);
            cmd.Parameters.AddWithValue("@name", name.Trim());
            cmd.Parameters.AddWithValue("@kind", kind.ToString().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@amt", amountMinor);
            cmd.Parameters.AddWithValue("@start", startMonth);
            cmd.Parameters.AddWithValue("@dur", dur);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<ScenarioItem>.Ok(new ScenarioItem(id, targetScenarioId, name.Trim(), kind, amountMinor, startMonth, dur));
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteScenarioItemAsync(string vaultId, string itemId, CancellationToken ct = default)
    {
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
            cmd.CommandText = "DELETE FROM scenario_items WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", itemId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    private static async Task<string> EnsureBaselineScenarioAsync(Microsoft.Data.Sqlite.SqliteConnection conn, CancellationToken ct)
    {
        await using (var q = conn.CreateCommand())
        {
            q.CommandText = "SELECT id FROM forecast_scenarios WHERE is_baseline = 1 LIMIT 1;";
            if (await q.ExecuteScalarAsync(ct).ConfigureAwait(false) is string existing)
            {
                return existing;
            }
        }

        var id = "scn_baseline";
        await using var ins = conn.CreateCommand();
        ins.CommandText = """
            INSERT OR IGNORE INTO forecast_scenarios (id, name, horizon_months, safety_buffer_minor, is_baseline, updated_at)
            VALUES (@id, 'Baseline', 6, 0, 1, @now);
            """;
        ins.Parameters.AddWithValue("@id", id);
        ins.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
        await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return id;
    }
}
