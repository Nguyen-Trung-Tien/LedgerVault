using System.Globalization;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class DebtService(
    ISqliteConnectionFactory connectionFactory,
    IAccountService accountService,
    ILogger<DebtService> logger) : IDebtService
{
    public async Task<Result<DebtDashboardOverview>> GetOverviewAsync(
        string vaultId,
        long extraMonthlyPaymentMinor = 0,
        CancellationToken ct = default)
    {
        var accRes = await accountService.ListAccountsAsync(vaultId, includeArchived: false, ct).ConfigureAwait(false);
        if (!accRes.IsSuccess || accRes.Value is null)
        {
            return Result<DebtDashboardOverview>.Fail(
                accRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<DebtDashboardOverview>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        try
        {
            var baseCurrency = "VND";
            await using (var mCmd = conn.CreateCommand())
            {
                mCmd.CommandText = "SELECT base_currency FROM vault_metadata LIMIT 1;";
                if (await mCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string c) baseCurrency = c;
            }

            var profiles = new Dictionary<string, (long Limit, int StmtDay, int DueDay, decimal Apr, long MinPay, int TotalInst, int PaidInst)>(StringComparer.Ordinal);
            await using (var pCmd = conn.CreateCommand())
            {
                pCmd.CommandText = """
                    SELECT account_id, credit_limit_minor, statement_day, due_day, annual_interest_rate_text,
                           minimum_payment_minor, total_installments, paid_installments
                    FROM debt_profiles;
                    """;
                await using var r = await pCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    var apr = decimal.TryParse(r.GetString(4), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;
                    profiles[r.GetString(0)] = (r.GetInt64(1), r.GetInt32(2), r.GetInt32(3), apr, r.GetInt64(5), r.GetInt32(6), r.GetInt32(7));
                }
            }

            var today = DateOnly.FromDateTime(DateTime.Now);
            var debts = new List<DebtItemOverview>();
            var liabilityAccounts = accRes.Value.Where(a =>
                a.Account.Type == AccountType.Liability
                || a.Account.SubType is AccountSubType.CreditCard or AccountSubType.Loan
                || profiles.ContainsKey(a.Account.Id));

            foreach (var acc in liabilityAccounts)
            {
                var rawBalance = acc.CurrentBalanceMinor;
                var bal = Math.Max(0L, rawBalance);
                var hasProf = profiles.TryGetValue(acc.Account.Id, out var prof);
                var limit = hasProf ? prof.Limit : 0L;
                var stmtDay = hasProf ? prof.StmtDay : 20;
                var dueDay = hasProf ? prof.DueDay : 5;
                var apr = hasProf ? prof.Apr : 18m;
                var minFloor = string.Equals(acc.Account.Currency, "USD", StringComparison.OrdinalIgnoreCase) ? 2_500L : 100_000L;
                var minPay = bal <= 0
                    ? 0L
                    : (hasProf && prof.MinPay > 0 ? Math.Min(bal, prof.MinPay) : Math.Min(bal, Math.Max(minFloor, bal / 20)));

                debts.Add(new DebtItemOverview(
                    AccountId: acc.Account.Id,
                    AccountName: acc.Account.Name,
                    SubType: acc.Account.SubType,
                    Currency: acc.Account.Currency,
                    CurrentBalanceMinor: bal,
                    CreditLimitMinor: limit,
                    AvailableCreditMinor: Math.Max(0L, limit - rawBalance),
                    StatementDay: stmtDay,
                    DueDay: dueDay,
                    NextStatementDate: ResolveNextMonthlyDate(today, stmtDay),
                    NextDueDate: ResolveNextMonthlyDate(today, dueDay),
                    AnnualInterestRatePercent: apr,
                    MinimumPaymentMinor: minPay,
                    TotalInstallments: hasProf ? prof.TotalInst : 0,
                    PaidInstallments: hasProf ? prof.PaidInst : 0));
            }

            var fxRates = await FxRateService.LoadLatestRatesMapAsync(conn, null, baseCurrency, ct).ConfigureAwait(false);

            var debtsInBase = debts
                .Select(d => d with
                {
                    CurrentBalanceMinor = ConvertToBaseMinor(d.CurrentBalanceMinor, d.Currency, baseCurrency, fxRates),
                    MinimumPaymentMinor = ConvertToBaseMinor(d.MinimumPaymentMinor, d.Currency, baseCurrency, fxRates),
                    Currency = baseCurrency
                })
                .ToList();

            var comparison = SimulatePayoffComparison(debtsInBase, Math.Max(0L, extraMonthlyPaymentMinor));
            return Result<DebtDashboardOverview>.Ok(new DebtDashboardOverview(
                BaseCurrency: baseCurrency,
                TotalDebtMinor: debts.Sum(d => ConvertToBaseMinor(d.CurrentBalanceMinor, d.Currency, baseCurrency, fxRates)),
                TotalMinimumPaymentMinor: debts.Sum(d => ConvertToBaseMinor(d.MinimumPaymentMinor, d.Currency, baseCurrency, fxRates)),
                Debts: debts,
                Comparison: comparison));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load debt overview.");
            return Result<DebtDashboardOverview>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    public async Task<Result<Unit>> UpsertDebtProfileAsync(UpsertDebtProfileRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.AccountId))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(request.VaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Unit>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO debt_profiles (account_id, credit_limit_minor, statement_day, due_day, annual_interest_rate_text, minimum_payment_minor, total_installments, paid_installments, maturity_date)
                VALUES (@accId, @limit, @stmt, @due, @apr, @minPay, @tot, @paid, @mat)
                ON CONFLICT(account_id) DO UPDATE SET
                    credit_limit_minor = excluded.credit_limit_minor,
                    statement_day = excluded.statement_day,
                    due_day = excluded.due_day,
                    annual_interest_rate_text = excluded.annual_interest_rate_text,
                    minimum_payment_minor = excluded.minimum_payment_minor,
                    total_installments = excluded.total_installments,
                    paid_installments = excluded.paid_installments,
                    maturity_date = excluded.maturity_date;
                """;
            cmd.Parameters.AddWithValue("@accId", request.AccountId);
            cmd.Parameters.AddWithValue("@limit", Math.Max(0L, request.CreditLimitMinor));
            cmd.Parameters.AddWithValue("@stmt", Math.Clamp(request.StatementDay, 1, 31));
            cmd.Parameters.AddWithValue("@due", Math.Clamp(request.DueDay, 1, 31));
            cmd.Parameters.AddWithValue("@apr", request.AnnualInterestRatePercent.ToString("0.####", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@minPay", Math.Max(0L, request.MinimumPaymentMinor));
            cmd.Parameters.AddWithValue("@tot", Math.Max(0, request.TotalInstallments));
            cmd.Parameters.AddWithValue("@paid", Math.Max(0, request.PaidInstallments));
            cmd.Parameters.AddWithValue("@mat", (object?)request.MaturityDate ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteDebtProfileAsync(string vaultId, string accountId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accountId))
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
            cmd.CommandText = "DELETE FROM debt_profiles WHERE account_id = @accId;";
            cmd.Parameters.AddWithValue("@accId", accountId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<JournalEntry>> RecordDebtPaymentAsync(
        RecordDebtPaymentRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.VaultId)
            || string.IsNullOrWhiteSpace(request.DebtAccountId)
            || string.IsNullOrWhiteSpace(request.PaymentAccountId))
        {
            return Result<JournalEntry>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (string.Equals(request.DebtAccountId, request.PaymentAccountId, StringComparison.Ordinal))
        {
            return Result<JournalEntry>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (request.PrincipalMinor <= 0 || request.InterestMinor < 0)
        {
            return Result<JournalEntry>.Fail(ErrorCodes.ValidationInvalidAmount, ErrorI18nKeys.ValidationInvalidAmount);
        }

        var totalPayment = checked(request.PrincipalMinor + request.InterestMinor);
        var now = DateTimeOffset.UtcNow.ToString("O");
        var entryId = $"je_{Guid.NewGuid():N}";
        var desc = string.IsNullOrWhiteSpace(request.Notes) ? "Debt / Card Payment" : request.Notes.Trim();

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(request.VaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<JournalEntry>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            var lines = new List<(string AccountId, string Direction, long AmountMinor, string Memo)>
            {
                (request.DebtAccountId, "DEBIT", request.PrincipalMinor, "Principal payment"),
                (request.PaymentAccountId, "CREDIT", totalPayment, "Debt payment outflow")
            };

            if (request.InterestMinor > 0)
            {
                string? interestAccountId = request.InterestExpenseAccountId;
                if (string.IsNullOrWhiteSpace(interestAccountId))
                {
                    await using var findExp = conn.CreateCommand();
                    findExp.Transaction = tx;
                    findExp.CommandText = "SELECT id FROM accounts WHERE type = 'EXPENSE' AND UPPER(currency) = UPPER(@cur) LIMIT 1;";
                    findExp.Parameters.AddWithValue("@cur", request.Currency);
                    interestAccountId = await findExp.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
                }

                if (string.IsNullOrWhiteSpace(interestAccountId))
                {
                    // Auto-create system EXPENSE offset account for interest/fees so payment never fails on a fresh vault
                    var newExpId = $"acc_{Guid.NewGuid():N}";
                    var normCur = request.Currency.Trim().ToUpperInvariant();
                    var expExp = string.Equals(normCur, "USD", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
                    await using var createExpCmd = conn.CreateCommand();
                    createExpCmd.Transaction = tx;
                    createExpCmd.CommandText = """
                        INSERT INTO accounts (id, name, type, sub_type, currency, currency_exponent, is_liquid, is_archived, version, created_at, updated_at)
                        VALUES (@id, @name, 'EXPENSE', 'CASH', @cur, @exp, 0, 0, 1, @now, @now);
                        """;
                    createExpCmd.Parameters.AddWithValue("@id", newExpId);
                    createExpCmd.Parameters.AddWithValue("@name", $"Chi phí lãi vay ({normCur})");
                    createExpCmd.Parameters.AddWithValue("@cur", normCur);
                    createExpCmd.Parameters.AddWithValue("@exp", expExp);
                    createExpCmd.Parameters.AddWithValue("@now", now);
                    await createExpCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    interestAccountId = newExpId;
                }

                lines.Add((interestAccountId, "DEBIT", request.InterestMinor, "Interest / Fee"));
            }

            await using (var jeCmd = conn.CreateCommand())
            {
                jeCmd.Transaction = tx;
                jeCmd.CommandText = """
                    INSERT INTO journal_entries (
                        id, entry_date, description, status, entry_type,
                        notes, version, created_at, updated_at
                    ) VALUES (
                        @id, @date, @desc, 'POSTED', @type,
                        @notes, 1, @now, @now
                    );
                    """;
                jeCmd.Parameters.AddWithValue("@id", entryId);
                jeCmd.Parameters.AddWithValue("@date", request.EntryDate);
                jeCmd.Parameters.AddWithValue("@desc", desc);
                jeCmd.Parameters.AddWithValue("@type", lines.Count > 2 ? "SPLIT" : "TRANSFER");
                jeCmd.Parameters.AddWithValue("@notes", (object?)request.Notes ?? DBNull.Value);
                jeCmd.Parameters.AddWithValue("@now", now);
                await jeCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            var baseCurrency = await FxRateService.ReadBaseCurrencyAsync(conn, tx, ct).ConfigureAwait(false);
            var fxRate = await FxRateService.ResolveRateAsync(conn, tx, request.Currency, baseCurrency, ct).ConfigureAwait(false);
            var fxRateText = LedgerVault.Domain.Primitives.CurrencyConverter.FormatRate(fxRate);

            foreach (var line in lines)
            {
                var baseMinor = LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(
                    line.AmountMinor,
                    request.Currency,
                    baseCurrency,
                    fxRate);

                await using var jlCmd = conn.CreateCommand();
                jlCmd.Transaction = tx;
                jlCmd.CommandText = """
                    INSERT INTO journal_lines (
                        id, entry_id, account_id, category_id, direction,
                        amount_minor, currency, base_amount_minor, exchange_rate_snapshot, memo
                    ) VALUES (
                        @id, @eid, @aid, NULL, @dir,
                        @amt, @cur, @base_amt, @rate, @memo
                    );
                    """;
                jlCmd.Parameters.AddWithValue("@id", $"jl_{Guid.NewGuid():N}");
                jlCmd.Parameters.AddWithValue("@eid", entryId);
                jlCmd.Parameters.AddWithValue("@aid", line.AccountId);
                jlCmd.Parameters.AddWithValue("@dir", line.Direction);
                jlCmd.Parameters.AddWithValue("@amt", line.AmountMinor);
                jlCmd.Parameters.AddWithValue("@cur", request.Currency.ToUpperInvariant());
                jlCmd.Parameters.AddWithValue("@base_amt", baseMinor);
                jlCmd.Parameters.AddWithValue("@rate", fxRateText);
                jlCmd.Parameters.AddWithValue("@memo", line.Memo);
                await jlCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (request.IncrementInstallment)
            {
                await using var incCmd = conn.CreateCommand();
                incCmd.Transaction = tx;
                incCmd.CommandText = """
                    UPDATE debt_profiles
                    SET paid_installments = CASE
                        WHEN total_installments > 0 AND paid_installments < total_installments THEN paid_installments + 1
                        ELSE paid_installments
                    END
                    WHERE account_id = @aid;
                    """;
                incCmd.Parameters.AddWithValue("@aid", request.DebtAccountId);
                await incCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using (var auditCmd = conn.CreateCommand())
            {
                auditCmd.Transaction = tx;
                auditCmd.CommandText = """
                    INSERT INTO audit_logs (id, occurred_at, event_code, entity_type, entity_id, metadata_json)
                    VALUES (@id, @at, 'DEBT_PAYMENT_RECORDED', 'journal_entry', @eid, @meta);
                    """;
                auditCmd.Parameters.AddWithValue("@id", $"aud_{Guid.NewGuid():N}");
                auditCmd.Parameters.AddWithValue("@at", now);
                auditCmd.Parameters.AddWithValue("@eid", entryId);
                auditCmd.Parameters.AddWithValue("@meta", $"{{\"debtAccountId\":\"{request.DebtAccountId}\",\"principalMinor\":{request.PrincipalMinor},\"interestMinor\":{request.InterestMinor}}}");
                await auditCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return Result<JournalEntry>.Ok(new JournalEntry(
                entryId,
                request.EntryDate,
                desc,
                EntryStatus.Posted,
                lines.Count > 2 ? EntryType.Split : EntryType.Transfer,
                null, null, null, null,
                request.Notes,
                1,
                now,
                now));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to record debt payment for {AccountId}.", request.DebtAccountId);
            return Result<JournalEntry>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public static DebtPayoffComparison SimulatePayoffComparison(IReadOnlyList<DebtItemOverview> debts, long extraMonthlyMinor)
    {
        var active = debts.Where(d => d.CurrentBalanceMinor > 0).ToList();
        if (active.Count == 0)
        {
            var zero = new PayoffStrategyResult("None", 0, 0, 0);
            return new DebtPayoffComparison(zero with { StrategyName = "Snowball" }, zero with { StrategyName = "Avalanche" }, 0, 0);
        }

        var snowball = RunPayoff("Snowball", active, extraMonthlyMinor, avalanche: false);
        var avalanche = RunPayoff("Avalanche", active, extraMonthlyMinor, avalanche: true);
        return new DebtPayoffComparison(
            Snowball: snowball,
            Avalanche: avalanche,
            InterestSavedByAvalancheMinor: snowball.TotalInterestMinor - avalanche.TotalInterestMinor,
            MonthsSavedByAvalanche: snowball.MonthsToPayoff - avalanche.MonthsToPayoff);
    }

    private static PayoffStrategyResult RunPayoff(string name, List<DebtItemOverview> source, long extraMonthlyMinor, bool avalanche)
    {
        var balances = source.Select(d => (decimal)d.CurrentBalanceMinor).ToArray();
        var monthlyRates = source.Select(d => d.AnnualInterestRatePercent / 100m / 12m).ToArray();
        var mins = source.Select(d => (decimal)Math.Max(1L, d.MinimumPaymentMinor)).ToArray();

        decimal totalInterest = 0m;
        decimal totalPaid = 0m;
        var month = 0;
        const int maxMonths = 360;

        while (month < maxMonths && balances.Any(b => b > 0.5m))
        {
            month++;
            decimal freedMinPool = extraMonthlyMinor;

            // Accrue monthly interest
            for (var i = 0; i < balances.Length; i++)
            {
                if (balances[i] <= 0m) continue;
                var interest = Math.Round(balances[i] * monthlyRates[i], 0, MidpointRounding.AwayFromZero);
                balances[i] += interest;
                totalInterest += interest;
            }

            // Pay minimums first
            for (var i = 0; i < balances.Length; i++)
            {
                if (balances[i] <= 0m)
                {
                    freedMinPool += mins[i];
                    continue;
                }

                var pay = Math.Min(balances[i], mins[i]);
                balances[i] -= pay;
                totalPaid += pay;
                if (pay < mins[i])
                {
                    freedMinPool += mins[i] - pay;
                }
            }

            // Apply snowball/avalanche surplus to priority target(s)
            var order = Enumerable.Range(0, balances.Length)
                .Where(i => balances[i] > 0m)
                .OrderBy(i => avalanche ? -monthlyRates[i] : balances[i])
                .ToList();

            foreach (var idx in order)
            {
                if (freedMinPool <= 0m) break;
                var extraPay = Math.Min(balances[idx], freedMinPool);
                balances[idx] -= extraPay;
                freedMinPool -= extraPay;
                totalPaid += extraPay;
            }
        }

        var isUnpayable = balances.Any(b => b > 0.5m);
        return new PayoffStrategyResult(
            name,
            month,
            (long)Math.Round(totalInterest, MidpointRounding.AwayFromZero),
            (long)Math.Round(totalPaid, MidpointRounding.AwayFromZero),
            IsUnpayable: isUnpayable);
    }

    public static string ResolveNextMonthlyDate(DateOnly today, int targetDay)
    {
        var dayInThisMonth = Math.Clamp(targetDay, 1, DateTime.DaysInMonth(today.Year, today.Month));
        var candidate = new DateOnly(today.Year, today.Month, dayInThisMonth);
        if (candidate < today)
        {
            var nextMonth = today.AddMonths(1);
            var dayInNext = Math.Clamp(targetDay, 1, DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month));
            candidate = new DateOnly(nextMonth.Year, nextMonth.Month, dayInNext);
        }

        return candidate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static long ConvertToBaseMinor(long amountMinor, string currency, string baseCurrency, IReadOnlyDictionary<string, decimal> fxRates)
    {
        if (string.Equals(currency, baseCurrency, StringComparison.OrdinalIgnoreCase)) return amountMinor;
        var rate = fxRates.TryGetValue(currency, out var r) && r > 0m
            ? r
            : LedgerVault.Domain.Primitives.CurrencyConverter.GetDefaultMajorRate(currency, baseCurrency);
        return LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(amountMinor, currency, baseCurrency, rate);
    }
}
