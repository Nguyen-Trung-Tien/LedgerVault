using System.Globalization;
using System.Text.Json;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class RecurringService(
    ISqliteConnectionFactory connectionFactory,
    ILedgerService ledgerService,
    ILogger<RecurringService> logger) : IRecurringService
{
    private sealed record TemplatePayload(
        long AmountMinor,
        string Currency,
        string FromAccountId,
        string ToAccountId,
        string? CategoryId);

    public async Task<Result<RecurringDashboardSummary>> GetSummaryAsync(string vaultId, CancellationToken ct = default)
    {
        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<RecurringDashboardSummary>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        try
        {
            var baseCurrency = "VND";
            await using (var mCmd = conn.CreateCommand())
            {
                mCmd.CommandText = "SELECT base_currency FROM vault_metadata LIMIT 1;";
                if (await mCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string c)
                {
                    baseCurrency = c;
                }
            }

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var list = new List<RecurringRuleOverview>();
            decimal yearlyTotal = 0m;
            var overdue = 0;
            var dueSoon = 0;

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, name, frequency, interval_count, day_of_month, next_due_date, remind_days_before, entry_template_json, is_active, version
                FROM recurring_rules
                ORDER BY is_active DESC, next_due_date ASC;
                """;
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                var freq = Enum.TryParse<RecurringFrequency>(r.GetString(2), true, out var f) ? f : RecurringFrequency.Monthly;
                var rule = new RecurringRule(
                    Id: r.GetString(0),
                    Name: r.GetString(1),
                    Frequency: freq,
                    IntervalCount: r.GetInt32(3),
                    DayOfMonth: r.GetInt32(4),
                    NextDueDate: r.GetString(5),
                    RemindDaysBefore: r.GetInt32(6),
                    EntryTemplateJson: r.GetString(7),
                    IsActive: r.GetInt32(8) == 1,
                    Version: r.GetInt32(9));

                var payload = ParseTemplate(rule.EntryTemplateJson, baseCurrency);
                var dueDate = DateOnly.TryParse(rule.NextDueDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : today;
                var daysUntil = dueDate.DayNumber - today.DayNumber;

                var bucket = !rule.IsActive
                    ? "Paused"
                    : daysUntil < 0
                        ? "Overdue"
                        : daysUntil <= Math.Max(3, rule.RemindDaysBefore)
                            ? "DueSoon"
                            : "Active";

                if (bucket == "Overdue") overdue++;
                if (bucket == "DueSoon") dueSoon++;

                if (rule.IsActive)
                {
                    var occurrencesPerYear = freq switch
                    {
                        RecurringFrequency.Weekly => 52m / Math.Max(1, rule.IntervalCount),
                        RecurringFrequency.Quarterly => 4m / Math.Max(1, rule.IntervalCount),
                        RecurringFrequency.Yearly => 1m / Math.Max(1, rule.IntervalCount),
                        _ => 12m / Math.Max(1, rule.IntervalCount)
                    };
                    var amountInBase = string.Equals(payload.Currency, baseCurrency, StringComparison.OrdinalIgnoreCase)
                        ? payload.AmountMinor
                        : (string.Equals(payload.Currency, "USD", StringComparison.OrdinalIgnoreCase) && string.Equals(baseCurrency, "VND", StringComparison.OrdinalIgnoreCase)
                            ? (long)Math.Round((payload.AmountMinor / 100m) * 25000m, MidpointRounding.AwayFromZero)
                            : (string.Equals(payload.Currency, "VND", StringComparison.OrdinalIgnoreCase) && string.Equals(baseCurrency, "USD", StringComparison.OrdinalIgnoreCase)
                                ? (long)Math.Round((payload.AmountMinor * 0.00004m) * 100m, MidpointRounding.AwayFromZero)
                                : payload.AmountMinor));
                    yearlyTotal += amountInBase * occurrencesPerYear;
                }

                list.Add(new RecurringRuleOverview(
                    Rule: rule,
                    DueBucket: bucket,
                    DaysUntilDue: daysUntil,
                    AmountMinor: payload.AmountMinor,
                    Currency: payload.Currency,
                    FromAccountId: payload.FromAccountId,
                    ToAccountId: payload.ToAccountId,
                    CategoryId: payload.CategoryId));
            }

            var yearlyMinor = (long)Math.Round(yearlyTotal, MidpointRounding.AwayFromZero);
            var monthlyMinor = (long)Math.Round(yearlyTotal / 12m, MidpointRounding.AwayFromZero);

            return Result<RecurringDashboardSummary>.Ok(new RecurringDashboardSummary(
                BaseCurrency: baseCurrency,
                AnnualizedMonthlyMinor: monthlyMinor,
                AnnualizedYearlyMinor: yearlyMinor,
                OverdueCount: overdue,
                DueSoonCount: dueSoon,
                Rules: list));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load recurring summary.");
            return Result<RecurringDashboardSummary>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    public async Task<Result<RecurringRule>> SaveRuleAsync(SaveRecurringRuleRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.AmountMinor <= 0
            || string.IsNullOrWhiteSpace(request.FromAccountId) || string.IsNullOrWhiteSpace(request.ToAccountId)
            || string.Equals(request.FromAccountId, request.ToAccountId, StringComparison.Ordinal))
        {
            return Result<RecurringRule>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (Guards.IsoDate(request.NextDueDate, "nextDueDate") is { } dateErr)
        {
            return Result<RecurringRule>.Fail(dateErr);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(request.VaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<RecurringRule>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            var id = string.IsNullOrWhiteSpace(request.RuleId) ? $"rec_{Guid.NewGuid():N}" : request.RuleId;
            var payloadJson = JsonSerializer.Serialize(new TemplatePayload(
                request.AmountMinor,
                request.Currency.ToUpperInvariant(),
                request.FromAccountId,
                request.ToAccountId,
                request.CategoryId));

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO recurring_rules (id, name, frequency, interval_count, day_of_month, next_due_date, remind_days_before, entry_template_json, is_active, version)
                VALUES (@id, @name, @freq, @interval, @dom, @due, @remind, @json, @active, 1)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    frequency = excluded.frequency,
                    interval_count = excluded.interval_count,
                    day_of_month = excluded.day_of_month,
                    next_due_date = excluded.next_due_date,
                    remind_days_before = excluded.remind_days_before,
                    entry_template_json = excluded.entry_template_json,
                    is_active = excluded.is_active,
                    version = recurring_rules.version + 1;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", request.Name.Trim());
            cmd.Parameters.AddWithValue("@freq", request.Frequency.ToString().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@interval", Math.Max(1, request.IntervalCount));
            cmd.Parameters.AddWithValue("@dom", Math.Clamp(request.DayOfMonth, 1, 31));
            cmd.Parameters.AddWithValue("@due", request.NextDueDate);
            cmd.Parameters.AddWithValue("@remind", Math.Clamp(request.RemindDaysBefore, 0, 30));
            cmd.Parameters.AddWithValue("@json", payloadJson);
            cmd.Parameters.AddWithValue("@active", request.IsActive ? 1 : 0);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<RecurringRule>.Ok(new RecurringRule(
                id, request.Name.Trim(), request.Frequency, Math.Max(1, request.IntervalCount),
                Math.Clamp(request.DayOfMonth, 1, 31), request.NextDueDate, request.RemindDaysBefore, payloadJson, request.IsActive, 1));
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<JournalEntry>> PostOccurrenceAsync(string vaultId, string ruleId, CancellationToken ct = default)
    {
        var summaryRes = await GetSummaryAsync(vaultId, ct).ConfigureAwait(false);
        if (!summaryRes.IsSuccess || summaryRes.Value is null)
        {
            return Result<JournalEntry>.Fail(
                summaryRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        var match = summaryRes.Value.Rules.FirstOrDefault(r => string.Equals(r.Rule.Id, ruleId, StringComparison.Ordinal));
        if (match is null)
        {
            return Result<JournalEntry>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        // Resolve base currency conversion snapshot if recurring rule currency != vault base_currency
        var baseMinor = match.AmountMinor;
        var fxText = "1";
        if (!string.Equals(match.Currency, summaryRes.Value.BaseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            var rate = string.Equals(match.Currency, "USD", StringComparison.OrdinalIgnoreCase) && string.Equals(summaryRes.Value.BaseCurrency, "VND", StringComparison.OrdinalIgnoreCase)
                ? 25000m
                : string.Equals(match.Currency, "VND", StringComparison.OrdinalIgnoreCase) && string.Equals(summaryRes.Value.BaseCurrency, "USD", StringComparison.OrdinalIgnoreCase)
                    ? 0.00004m
                    : 1m;
            var srcScale = string.Equals(match.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? 100m : 1m;
            var dstScale = string.Equals(summaryRes.Value.BaseCurrency, "USD", StringComparison.OrdinalIgnoreCase) ? 100m : 1m;
            baseMinor = (long)Math.Round((match.AmountMinor / srcScale) * rate * dstScale, MidpointRounding.AwayFromZero);
            fxText = rate.ToString("0.######", CultureInfo.InvariantCulture);
        }

        // Idempotent hash keyed by ruleId + dueDate so the same occurrence cannot be posted twice
        var idempotentHash = $"REC:{match.Rule.Id}:{match.Rule.NextDueDate}";
        var req = new PostJournalEntryRequest(
            VaultId: vaultId,
            EntryDate: match.Rule.NextDueDate,
            Description: match.Rule.Name,
            EntryType: EntryType.Standard,
            Lines:
            [
                new JournalLineInput(match.ToAccountId, match.CategoryId, LineDirection.Debit, match.AmountMinor, match.Currency, baseMinor, fxText, "Recurring"),
                new JournalLineInput(match.FromAccountId, match.CategoryId, LineDirection.Credit, match.AmountMinor, match.Currency, baseMinor, fxText, "Recurring")
            ],
            RecurringRuleId: match.Rule.Id,
            ImportHash: idempotentHash,
            Notes: $"Auto-posted recurring rule {match.Rule.Name}");

        var postRes = await ledgerService.PostJournalEntryAsync(req, ct).ConfigureAwait(false);
        if (!postRes.IsSuccess || postRes.Value is null)
        {
            return postRes;
        }

        var advanceRes = await AdvanceNextDueDateAsync(vaultId, match.Rule, ct).ConfigureAwait(false);
        if (!advanceRes.IsSuccess)
        {
            logger.LogWarning("Recurring entry {EntryId} posted, but failed to advance next_due_date for rule {RuleId}.", postRes.Value.Id, match.Rule.Id);
        }

        return postRes;
    }

    public async Task<Result<RecurringRule>> SkipOccurrenceAsync(string vaultId, string ruleId, CancellationToken ct = default)
    {
        var summaryRes = await GetSummaryAsync(vaultId, ct).ConfigureAwait(false);
        var match = summaryRes.Value?.Rules.FirstOrDefault(r => string.Equals(r.Rule.Id, ruleId, StringComparison.Ordinal));
        if (match is null)
        {
            return Result<RecurringRule>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        var nextDue = ComputeNextDueDate(match.Rule);
        await AdvanceNextDueDateAsync(vaultId, match.Rule, ct).ConfigureAwait(false);
        return Result<RecurringRule>.Ok(match.Rule with { NextDueDate = nextDue, Version = match.Rule.Version + 1 });
    }

    public async Task<Result<Unit>> DeleteRuleAsync(string vaultId, string ruleId, CancellationToken ct = default)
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
            cmd.CommandText = "DELETE FROM recurring_rules WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", ruleId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public static string ComputeNextDueDate(RecurringRule rule)
    {
        var current = DateOnly.TryParse(rule.NextDueDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : DateOnly.FromDateTime(DateTime.UtcNow);

        var step = Math.Max(1, rule.IntervalCount);
        DateOnly next = rule.Frequency switch
        {
            RecurringFrequency.Weekly => current.AddDays(7 * step),
            RecurringFrequency.Quarterly => ClampDayOfMonth(current.AddMonths(3 * step), rule.DayOfMonth),
            RecurringFrequency.Yearly => ClampDayOfMonth(current.AddYears(step), rule.DayOfMonth),
            _ => ClampDayOfMonth(current.AddMonths(step), rule.DayOfMonth)
        };

        return next.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static DateOnly ClampDayOfMonth(DateOnly targetMonth, int desiredDay)
    {
        var maxDay = DateTime.DaysInMonth(targetMonth.Year, targetMonth.Month);
        return new DateOnly(targetMonth.Year, targetMonth.Month, Math.Clamp(desiredDay, 1, maxDay));
    }

    private async Task<Result<Unit>> AdvanceNextDueDateAsync(string vaultId, RecurringRule rule, CancellationToken ct)
    {
        var nextDue = ComputeNextDueDate(rule);
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Unit>.Fail(connRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE recurring_rules SET next_due_date = @next, version = version + 1 WHERE id = @id;";
            cmd.Parameters.AddWithValue("@next", nextDue);
            cmd.Parameters.AddWithValue("@id", rule.Id);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    private static TemplatePayload ParseTemplate(string json, string fallbackCurrency)
    {
        try
        {
            return JsonSerializer.Deserialize<TemplatePayload>(json)
                ?? new TemplatePayload(0, fallbackCurrency, string.Empty, string.Empty, null);
        }
        catch
        {
            return new TemplatePayload(0, fallbackCurrency, string.Empty, string.Empty, null);
        }
    }
}
