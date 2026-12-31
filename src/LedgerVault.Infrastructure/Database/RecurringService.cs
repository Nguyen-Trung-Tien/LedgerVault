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

            var fxRates = await FxRateService.LoadLatestRatesMapAsync(conn, null, baseCurrency, ct).ConfigureAwait(false);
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
                    var fxRate = fxRates.TryGetValue(payload.Currency, out var rRate) && rRate > 0m
                        ? rRate
                        : LedgerVault.Domain.Primitives.CurrencyConverter.GetDefaultMajorRate(payload.Currency, baseCurrency);
                    var amountInBase = LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(
                        payload.AmountMinor, payload.Currency, baseCurrency, fxRate);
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
        _ = ledgerService;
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

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<JournalEntry>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            var baseCurrency = await FxRateService.ReadBaseCurrencyAsync(conn, tx, ct).ConfigureAwait(false);
            var fxRate = await FxRateService.ResolveRateAsync(conn, tx, match.Currency, baseCurrency, ct).ConfigureAwait(false);
            var baseMinor = LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(
                match.AmountMinor, match.Currency, baseCurrency, fxRate);
            var fxText = LedgerVault.Domain.Primitives.CurrencyConverter.FormatRate(fxRate);

            // Validate both accounts exist and match currency
            foreach (var accId in new[] { match.ToAccountId, match.FromAccountId })
            {
                await using var accCmd = conn.CreateCommand();
                accCmd.Transaction = tx;
                accCmd.CommandText = "SELECT currency FROM accounts WHERE id = @id LIMIT 1;";
                accCmd.Parameters.AddWithValue("@id", accId);
                var accCur = await accCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
                if (string.IsNullOrWhiteSpace(accCur))
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.DbConstraintViolation);
                }
                if (!string.Equals(accCur, match.Currency, StringComparison.OrdinalIgnoreCase))
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ValidationCurrencyMismatch);
                }
            }

            // P0-08: Atomic single-transaction insert of journal_entry + journal_lines + advance next_due_date
            var entryId = LedgerVault.Domain.Primitives.EntityId.New();
            var now = DateTimeOffset.UtcNow.ToString("O");
            var idempotentHash = $"REC:{match.Rule.Id}:{match.Rule.NextDueDate}";
            var notes = $"Auto-posted recurring rule {match.Rule.Name}";

            await using (var jeCmd = conn.CreateCommand())
            {
                jeCmd.Transaction = tx;
                jeCmd.CommandText = """
                    INSERT INTO journal_entries (
                        id, entry_date, description, status, entry_type,
                        reversed_entry_id, import_batch_id, recurring_rule_id,
                        import_hash, notes, version, created_at, updated_at
                    ) VALUES (
                        @id, @date, @desc, 'POSTED', 'STANDARD',
                        NULL, NULL, @rule_id,
                        @hash, @notes, 1, @now, @now
                    );
                    """;
                jeCmd.Parameters.AddWithValue("@id", entryId);
                jeCmd.Parameters.AddWithValue("@date", match.Rule.NextDueDate);
                jeCmd.Parameters.AddWithValue("@desc", match.Rule.Name);
                jeCmd.Parameters.AddWithValue("@rule_id", match.Rule.Id);
                jeCmd.Parameters.AddWithValue("@hash", idempotentHash);
                jeCmd.Parameters.AddWithValue("@notes", notes);
                jeCmd.Parameters.AddWithValue("@now", now);
                await jeCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            var lineDefs = new[]
            {
                (AccountId: match.ToAccountId, Direction: "DEBIT"),
                (AccountId: match.FromAccountId, Direction: "CREDIT")
            };
            foreach (var l in lineDefs)
            {
                await using var jlCmd = conn.CreateCommand();
                jlCmd.Transaction = tx;
                jlCmd.CommandText = """
                    INSERT INTO journal_lines (
                        id, entry_id, account_id, category_id, direction,
                        amount_minor, currency, base_amount_minor, exchange_rate_snapshot, memo
                    ) VALUES (
                        @id, @eid, @aid, @cid, @dir,
                        @amt, @cur, @base_amt, @rate, 'Recurring'
                    );
                    """;
                jlCmd.Parameters.AddWithValue("@id", LedgerVault.Domain.Primitives.EntityId.New());
                jlCmd.Parameters.AddWithValue("@eid", entryId);
                jlCmd.Parameters.AddWithValue("@aid", l.AccountId);
                jlCmd.Parameters.AddWithValue("@cid", (object?)match.CategoryId ?? DBNull.Value);
                jlCmd.Parameters.AddWithValue("@dir", l.Direction);
                jlCmd.Parameters.AddWithValue("@amt", match.AmountMinor);
                jlCmd.Parameters.AddWithValue("@cur", match.Currency.ToUpperInvariant());
                jlCmd.Parameters.AddWithValue("@base_amt", baseMinor);
                jlCmd.Parameters.AddWithValue("@rate", fxText);
                await jlCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            var nextDue = ComputeNextDueDate(match.Rule);
            await using (var advCmd = conn.CreateCommand())
            {
                advCmd.Transaction = tx;
                advCmd.CommandText = """
                    UPDATE recurring_rules
                    SET next_due_date = @next, version = version + 1, updated_at = @now
                    WHERE id = @id AND version = @ver;
                    """;
                advCmd.Parameters.AddWithValue("@next", nextDue);
                advCmd.Parameters.AddWithValue("@now", now);
                advCmd.Parameters.AddWithValue("@id", match.Rule.Id);
                advCmd.Parameters.AddWithValue("@ver", match.Rule.Version);
                var updated = await advCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (updated == 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ConflictOptimisticLock);
                }
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);

            return Result<JournalEntry>.Ok(new JournalEntry(
                Id: entryId,
                EntryDate: match.Rule.NextDueDate,
                Description: match.Rule.Name,
                Status: EntryStatus.Posted,
                EntryType: EntryType.Standard,
                ReversedEntryId: null,
                ImportBatchId: null,
                RecurringRuleId: match.Rule.Id,
                ImportHash: idempotentHash,
                Notes: notes,
                Version: 1,
                CreatedAt: now,
                UpdatedAt: now));
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode is 19 or 2067 or 787)
        {
            return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.DbConstraintViolation);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to post recurring rule {RuleId}.", ruleId);
            return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.InternalUnexpected);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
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
        var advRes = await AdvanceNextDueDateAsync(vaultId, match.Rule, ct).ConfigureAwait(false);
        if (!advRes.IsSuccess)
        {
            return Result<RecurringRule>.Fail(advRes.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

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
