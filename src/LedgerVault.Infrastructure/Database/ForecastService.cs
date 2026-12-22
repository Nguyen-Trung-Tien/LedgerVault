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
    public async Task<Result<ForecastSimulationResult>> SimulateAsync(
        string vaultId,
        int horizonMonths = 6,
        long safetyBufferMinor = 0,
        IReadOnlySet<string>? disabledItemIds = null,
        CancellationToken ct = default)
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
            var scenarioId = await EnsureBaselineScenarioAsync(conn, ct).ConfigureAwait(false);
            var items = new List<ScenarioItem>();

            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT id, scenario_id, name, kind, amount_minor, start_month, duration_months
                    FROM scenario_items
                    WHERE scenario_id = @sid
                    ORDER BY start_month ASC, name ASC;
                    """;
                cmd.Parameters.AddWithValue("@sid", scenarioId);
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
            var baselineMonthlyIncome = h.MonthlyIncomeMinor;
            var baselineMonthlyExpense = Math.Max(h.MonthlyExpenseMinor, baselineMonthlyRecurring);

            var startMonthDate = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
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

                var startBal = runningBalance;
                var endBal = startBal + baselineMonthlyIncome - baselineMonthlyExpense + whatIfNet;
                var isNeg = endBal < 0;
                var isBelow = endBal < safetyBufferMinor;
                if (isNeg) negCount++;
                if (isBelow) belowBufCount++;

                months.Add(new ForecastMonthPoint(
                    MonthKey: monthKey,
                    StartingBalanceMinor: startBal,
                    ExpectedIncomeMinor: baselineMonthlyIncome,
                    ExpectedExpenseMinor: baselineMonthlyExpense,
                    WhatIfNetMinor: whatIfNet,
                    EndingBalanceMinor: endBal,
                    IsNegative: isNeg,
                    IsBelowSafetyBuffer: isBelow));

                runningBalance = endBal;
            }

            return Result<ForecastSimulationResult>.Ok(new ForecastSimulationResult(
                ScenarioId: scenarioId,
                ScenarioName: "Baseline + What-If",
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
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name) || amountMinor <= 0)
        {
            return Result<ScenarioItem>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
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
            var scenarioId = await EnsureBaselineScenarioAsync(conn, ct).ConfigureAwait(false);
            var id = $"sci_{Guid.NewGuid():N}";
            var dur = Math.Max(1, durationMonths);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO scenario_items (id, scenario_id, name, kind, amount_minor, start_month, duration_months)
                VALUES (@id, @sid, @name, @kind, @amt, @start, @dur);
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@sid", scenarioId);
            cmd.Parameters.AddWithValue("@name", name.Trim());
            cmd.Parameters.AddWithValue("@kind", kind.ToString().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@amt", amountMinor);
            cmd.Parameters.AddWithValue("@start", startMonth);
            cmd.Parameters.AddWithValue("@dur", dur);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<ScenarioItem>.Ok(new ScenarioItem(id, scenarioId, name.Trim(), kind, amountMinor, startMonth, dur));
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
