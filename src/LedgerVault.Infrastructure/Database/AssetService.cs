using System.Globalization;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class AssetService(
    ISqliteConnectionFactory connectionFactory,
    IAccountService accountService,
    ILogger<AssetService> logger) : IAssetService
{
    public async Task<Result<AssetPortfolioOverview>> GetPortfolioAsync(string vaultId, CancellationToken ct = default)
    {
        var accRes = await accountService.ListAccountsAsync(vaultId, includeArchived: false, ct).ConfigureAwait(false);
        if (!accRes.IsSuccess || accRes.Value is null)
        {
            return Result<AssetPortfolioOverview>.Fail(
                accRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<AssetPortfolioOverview>.Fail(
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

            var latestVal = new Dictionary<string, (string Date, string Qty, long UnitPrice, long TotalVal)>(StringComparer.Ordinal);
            await using (var vCmd = conn.CreateCommand())
            {
                vCmd.CommandText = """
                    SELECT account_id, valuation_date, quantity_text, unit_price_minor, total_value_minor
                    FROM asset_valuations
                    ORDER BY valuation_date DESC, rowid DESC;
                    """;
                await using var r = await vCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    var accId = r.GetString(0);
                    if (!latestVal.ContainsKey(accId))
                    {
                        latestVal[accId] = (r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4));
                    }
                }
            }

            var savingsMap = await LoadSavingsProfilesAsync(conn, ct).ConfigureAwait(false);

            var holdings = new List<AssetHoldingOverview>();
            var assetAccounts = accRes.Value.Where(a => a.Account.Type == AccountType.Asset).ToList();

            foreach (var acc in assetAccounts)
            {
                var book = acc.CurrentBalanceMinor;
                var hasVal = latestVal.TryGetValue(acc.Account.Id, out var val);
                var marketVal = hasVal ? val.TotalVal : book;
                var pnl = marketVal - book;

                SavingsProfileSummary? sp = null;
                if (savingsMap.TryGetValue(acc.Account.Id, out var rawSp))
                {
                    var effectivePrincipal = book > 0 ? book : rawSp.PrincipalMinor;
                    var expectedInterest = 0L;
                    int? daysUntil = null;
                    if (string.Equals(rawSp.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(rawSp.MaturityDate)
                        && DateOnly.TryParseExact(rawSp.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sd)
                        && DateOnly.TryParseExact(rawSp.MaturityDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var md))
                    {
                        var termDays = Math.Max(0, md.DayNumber - sd.DayNumber);
                        expectedInterest = CalculateSavingsMaturityInterest(effectivePrincipal, rawSp.AnnualRatePercent, termDays);
                        daysUntil = md.DayNumber - DateOnly.FromDateTime(DateTime.Now).DayNumber;
                    }
                    sp = rawSp with
                    {
                        PrincipalMinor = effectivePrincipal,
                        ExpectedInterestMinor = expectedInterest,
                        DaysUntilMaturity = daysUntil
                    };
                }

                holdings.Add(new AssetHoldingOverview(
                    AccountId: acc.Account.Id,
                    AccountName: acc.Account.Name,
                    SubType: acc.Account.SubType,
                    Currency: acc.Account.Currency,
                    BookValueMinor: book,
                    LatestValuationMinor: marketVal,
                    UnrealizedPnlMinor: pnl,
                    LastValuationDate: hasVal ? val.Date : "—",
                    QuantityText: hasVal ? val.Qty : "1",
                    UnitPriceMinor: hasVal ? val.UnitPrice : marketVal,
                    SavingsProfile: sp));
            }

            var fxRates = await LoadLatestFxRatesAsync(conn, ct).ConfigureAwait(false);
            var totalPortfolio = holdings.Sum(h => ConvertToBaseMinor(Math.Max(0L, h.LatestValuationMinor), h.Currency, baseCurrency, fxRates));
            var totalPnl = holdings.Sum(h => ConvertToBaseMinor(h.UnrealizedPnlMinor, h.Currency, baseCurrency, fxRates));
            var totalExpectedInterest = holdings
                .Where(h => h.SavingsProfile is { Status: "ACTIVE", ExpectedInterestMinor: > 0 })
                .Sum(h => ConvertToBaseMinor(h.SavingsProfile!.ExpectedInterestMinor, h.Currency, baseCurrency, fxRates));

            var allocations = holdings
                .GroupBy(h => h.SubType)
                .Select(g =>
                {
                    var sum = g.Sum(x => ConvertToBaseMinor(Math.Max(0L, x.LatestValuationMinor), x.Currency, baseCurrency, fxRates));
                    var pct = totalPortfolio > 0 ? Math.Round(sum * 100m / totalPortfolio, 1, MidpointRounding.AwayFromZero) : 0m;
                    var brush = g.Key switch
                    {
                        AccountSubType.Cash or AccountSubType.Bank => "Brush.Accent.Brand",
                        AccountSubType.Savings => "Brush.Status.Income",
                        AccountSubType.Gold => "Brush.Accent.Signature",
                        AccountSubType.Investment => "Brush.Status.Transfer",
                        _ => "Brush.Status.Warning"
                    };
                    return new AssetAllocationItem(g.Key.ToString(), sum, pct, brush);
                })
                .OrderByDescending(a => a.TotalMinor)
                .ToList();

            return Result<AssetPortfolioOverview>.Ok(new AssetPortfolioOverview(
                BaseCurrency: baseCurrency,
                TotalPortfolioMinor: totalPortfolio,
                TotalUnrealizedPnlMinor: totalPnl,
                Allocations: allocations,
                Holdings: holdings,
                TotalExpectedSavingsInterestMinor: totalExpectedInterest));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load asset portfolio.");
            return Result<AssetPortfolioOverview>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    public async Task<Result<AssetValuation>> RecordValuationAsync(
        string vaultId,
        string accountId,
        string valuationDate,
        decimal quantity,
        long unitPriceMinor,
        ValuationSource source = ValuationSource.Manual,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accountId) || quantity <= 0m || unitPriceMinor < 0)
        {
            return Result<AssetValuation>.Fail(ErrorCodes.ValidationInvalidAmount, ErrorI18nKeys.ValidationInvalidAmount);
        }

        if (Application.Validation.Guards.IsoDate(valuationDate, "valuationDate") is { } dateErr)
        {
            return Result<AssetValuation>.Fail(dateErr);
        }

        var totalMinor = (long)Math.Round(quantity * unitPriceMinor, MidpointRounding.AwayFromZero);
        var qtyText = quantity.ToString("0.########", CultureInfo.InvariantCulture);
        var id = $"val_{Guid.NewGuid():N}";

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<AssetValuation>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO asset_valuations (id, account_id, valuation_date, quantity_text, unit_price_minor, total_value_minor, source)
                VALUES (@id, @accId, @date, @qty, @unit, @total, @src);
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@accId", accountId);
            cmd.Parameters.AddWithValue("@date", valuationDate);
            cmd.Parameters.AddWithValue("@qty", qtyText);
            cmd.Parameters.AddWithValue("@unit", unitPriceMinor);
            cmd.Parameters.AddWithValue("@total", totalMinor);
            cmd.Parameters.AddWithValue("@src", source == ValuationSource.MaturityCalc ? "MATURITY_CALC" : "MANUAL");
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<AssetValuation>.Ok(new AssetValuation(id, accountId, valuationDate, qtyText, unitPriceMinor, totalMinor, source));
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteValuationsAsync(string vaultId, string accountId, CancellationToken ct = default)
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
            cmd.CommandText = "DELETE FROM asset_valuations WHERE account_id = @accId;";
            cmd.Parameters.AddWithValue("@accId", accountId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> UpsertSavingsProfileAsync(UpsertSavingsProfileRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.VaultId) || string.IsNullOrWhiteSpace(request.AccountId))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (request.PrincipalMinor < 0 || request.AnnualRatePercent < 0m || request.EarlyRatePercent < 0m || request.TermMonths < 0)
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationInvalidAmount, ErrorI18nKeys.ValidationInvalidAmount);
        }

        if (!DateOnly.TryParseExact(request.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var startDate))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationInvalidDate, ErrorI18nKeys.ValidationInvalidDate);
        }

        var maturityDate = request.TermMonths > 0
            ? startDate.AddMonths(request.TermMonths).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;
        var rolloverDb = ToDbRolloverMode(request.RolloverMode);
        var now = DateTimeOffset.UtcNow.ToString("O");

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
                INSERT INTO savings_profiles (
                    account_id, principal_minor, annual_rate_text, early_rate_text,
                    term_months, start_date, maturity_date, rollover_mode, payout_account_id,
                    status, version, created_at, updated_at
                ) VALUES (
                    @aid, @principal, @rate, @early,
                    @term, @start, @maturity, @rollover, @payout,
                    'ACTIVE', 1, @now, @now
                )
                ON CONFLICT(account_id) DO UPDATE SET
                    principal_minor = excluded.principal_minor,
                    annual_rate_text = excluded.annual_rate_text,
                    early_rate_text = excluded.early_rate_text,
                    term_months = excluded.term_months,
                    start_date = excluded.start_date,
                    maturity_date = excluded.maturity_date,
                    rollover_mode = excluded.rollover_mode,
                    payout_account_id = excluded.payout_account_id,
                    status = CASE WHEN savings_profiles.status = 'SETTLED' THEN 'SETTLED' ELSE 'ACTIVE' END,
                    version = savings_profiles.version + 1,
                    updated_at = excluded.updated_at;
                """;
            cmd.Parameters.AddWithValue("@aid", request.AccountId);
            cmd.Parameters.AddWithValue("@principal", request.PrincipalMinor);
            cmd.Parameters.AddWithValue("@rate", request.AnnualRatePercent.ToString("0.######", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@early", request.EarlyRatePercent.ToString("0.######", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@term", request.TermMonths);
            cmd.Parameters.AddWithValue("@start", request.StartDate);
            cmd.Parameters.AddWithValue("@maturity", (object?)maturityDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@rollover", rolloverDb);
            cmd.Parameters.AddWithValue("@payout", (object?)request.PayoutAccountId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@now", now);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to upsert savings profile for {AccountId}.", request.AccountId);
            return Result<Unit>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteSavingsProfileAsync(string vaultId, string accountId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(vaultId) || string.IsNullOrWhiteSpace(accountId))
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
            cmd.CommandText = "DELETE FROM savings_profiles WHERE account_id = @aid;";
            cmd.Parameters.AddWithValue("@aid", accountId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> SettleSavingsAsync(SettleSavingsRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.VaultId) || string.IsNullOrWhiteSpace(request.SavingsAccountId))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (request.ActualInterestMinor < 0)
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationInvalidAmount, ErrorI18nKeys.ValidationInvalidAmount);
        }

        if (!DateOnly.TryParseExact(request.SettlementDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var settleDate))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationInvalidDate, ErrorI18nKeys.ValidationInvalidDate);
        }

        var needsPayout = request.Mode is SavingsSettlementMode.Withdraw or SavingsSettlementMode.EarlySettle or SavingsSettlementMode.RolloverPrincipalOnly;
        if (needsPayout && string.IsNullOrWhiteSpace(request.PayoutAccountId))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (needsPayout && string.Equals(request.SavingsAccountId, request.PayoutAccountId, StringComparison.Ordinal))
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
            await using var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            // Load savings account currency & current balance
            string savingsName;
            string savingsCurrency;
            int savingsExp;
            await using (var accCmd = conn.CreateCommand())
            {
                accCmd.Transaction = tx;
                accCmd.CommandText = "SELECT name, currency, currency_exponent FROM accounts WHERE id = @aid LIMIT 1;";
                accCmd.Parameters.AddWithValue("@aid", request.SavingsAccountId);
                await using var r = await accCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (!await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return Result<Unit>.Fail(ErrorCodes.IoFileNotFound, ErrorI18nKeys.IoFileNotFound);
                }
                savingsName = r.GetString(0);
                savingsCurrency = r.GetString(1);
                savingsExp = r.GetInt32(2);
            }

            if (needsPayout)
            {
                await using var payoutCmd = conn.CreateCommand();
                payoutCmd.Transaction = tx;
                payoutCmd.CommandText = "SELECT currency FROM accounts WHERE id = @pid LIMIT 1;";
                payoutCmd.Parameters.AddWithValue("@pid", request.PayoutAccountId!);
                var payoutCur = await payoutCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
                if (string.IsNullOrWhiteSpace(payoutCur))
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return Result<Unit>.Fail(ErrorCodes.IoFileNotFound, ErrorI18nKeys.IoFileNotFound);
                }

                if (!string.Equals(payoutCur, savingsCurrency, StringComparison.OrdinalIgnoreCase))
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<Unit>(
                        ErrorCodes.ValidationCurrencyMismatch,
                        new Dictionary<string, string>
                        {
                            ["expectedCurrency"] = savingsCurrency,
                            ["actualCurrency"] = payoutCur
                        });
                }
            }

            long currentBalance;
            await using (var balCmd = conn.CreateCommand())
            {
                balCmd.Transaction = tx;
                balCmd.CommandText = """
                    SELECT COALESCE(SUM(CASE WHEN jl.direction = 'DEBIT' THEN jl.amount_minor ELSE -jl.amount_minor END), 0)
                    FROM journal_lines jl
                    INNER JOIN journal_entries je ON je.id = jl.entry_id
                    WHERE jl.account_id = @aid AND je.status IN ('POSTED', 'RECONCILED', 'REVERSED');
                    """;
                balCmd.Parameters.AddWithValue("@aid", request.SavingsAccountId);
                currentBalance = Convert.ToInt64(await balCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
            }

            var termMonths = 0;
            string? currentStatus = null;
            string? currentMaturityDate = null;
            await using (var spCmd = conn.CreateCommand())
            {
                spCmd.Transaction = tx;
                spCmd.CommandText = "SELECT term_months, status, maturity_date FROM savings_profiles WHERE account_id = @aid LIMIT 1;";
                spCmd.Parameters.AddWithValue("@aid", request.SavingsAccountId);
                await using var spReader = await spCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await spReader.ReadAsync(ct).ConfigureAwait(false))
                {
                    termMonths = spReader.GetInt32(0);
                    currentStatus = spReader.GetString(1);
                    currentMaturityDate = spReader.IsDBNull(2) ? null : spReader.GetString(2);
                }
            }

            // P0-05: Strict idempotency — block settling an already-SETTLED savings book
            if (string.Equals(currentStatus, "SETTLED", StringComparison.OrdinalIgnoreCase))
            {
                await tx.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<Unit>(ErrorCodes.SavingsAlreadySettled);
            }

            var baseCurrency = await FxRateService.ReadBaseCurrencyAsync(conn, tx, ct).ConfigureAwait(false);
            var fxRate = await FxRateService.ResolveRateAsync(conn, tx, savingsCurrency, baseCurrency, ct).ConfigureAwait(false);
            var fxRateText = LedgerVault.Domain.Primitives.CurrencyConverter.FormatRate(fxRate);
            var settleHashBase = $"SAV_SETTLE:{request.SavingsAccountId}:{request.SettlementDate}:{request.Mode}:{currentMaturityDate ?? "NONE"}";

            // Guard against duplicate rollover/settlement for the exact same maturity cycle
            await using (var dupCmd = conn.CreateCommand())
            {
                dupCmd.Transaction = tx;
                dupCmd.CommandText = """
                    SELECT COUNT(1) FROM journal_entries
                    WHERE status != 'VOIDED' AND (import_hash = @h1 OR import_hash = @h2);
                    """;
                dupCmd.Parameters.AddWithValue("@h1", $"{settleHashBase}:INT");
                dupCmd.Parameters.AddWithValue("@h2", $"{settleHashBase}:PRN");
                var dupCount = Convert.ToInt64(await dupCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
                if (dupCount > 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<Unit>(ErrorCodes.SavingsAlreadySettled);
                }
            }

            var now = DateTimeOffset.UtcNow.ToString("O");
            var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();

            // 1. If actual interest > 0, ensure 'Interest Income' category + INCOME offset account and post Income entry
            if (request.ActualInterestMinor > 0)
            {
                var incomeAccId = await EnsureIncomeOffsetAccountAsync(conn, tx, savingsCurrency, savingsExp, now, ct).ConfigureAwait(false);
                var interestCatId = await EnsureInterestIncomeCategoryAsync(conn, tx, ct).ConfigureAwait(false);
                var targetForInterest = request.Mode == SavingsSettlementMode.RolloverPrincipalAndInterest
                    ? request.SavingsAccountId
                    : request.PayoutAccountId!;

                var intEntryId = $"je_{Guid.NewGuid():N}";
                var intDesc = request.Mode == SavingsSettlementMode.EarlySettle
                    ? $"Early Savings Interest — {savingsName}"
                    : $"Savings Interest — {savingsName}";
                var intBaseMinor = LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(
                    request.ActualInterestMinor, savingsCurrency, baseCurrency, fxRate);

                await InsertEntryAsync(conn, tx, intEntryId, request.SettlementDate, intDesc, "STANDARD", notes, $"{settleHashBase}:INT", now, ct).ConfigureAwait(false);
                await InsertLineAsync(conn, tx, intEntryId, targetForInterest, null, "DEBIT", request.ActualInterestMinor, savingsCurrency, intBaseMinor, fxRateText, "Interest received", ct).ConfigureAwait(false);
                await InsertLineAsync(conn, tx, intEntryId, incomeAccId, interestCatId, "CREDIT", request.ActualInterestMinor, savingsCurrency, intBaseMinor, fxRateText, "Savings interest income", ct).ConfigureAwait(false);
            }

            // 2. For Withdraw / EarlySettle, transfer principal out to PayoutAccount and mark profile SETTLED
            if (request.Mode is SavingsSettlementMode.Withdraw or SavingsSettlementMode.EarlySettle)
            {
                if (currentBalance > 0)
                {
                    var trEntryId = $"je_{Guid.NewGuid():N}";
                    var trDesc = request.Mode == SavingsSettlementMode.EarlySettle
                        ? $"Early Savings Withdrawal — {savingsName}"
                        : $"Savings Maturity Principal — {savingsName}";
                    var prnBaseMinor = LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(
                        currentBalance, savingsCurrency, baseCurrency, fxRate);

                    await InsertEntryAsync(conn, tx, trEntryId, request.SettlementDate, trDesc, "TRANSFER", notes, $"{settleHashBase}:PRN", now, ct).ConfigureAwait(false);
                    await InsertLineAsync(conn, tx, trEntryId, request.PayoutAccountId!, null, "DEBIT", currentBalance, savingsCurrency, prnBaseMinor, fxRateText, "Principal payout", ct).ConfigureAwait(false);
                    await InsertLineAsync(conn, tx, trEntryId, request.SavingsAccountId, null, "CREDIT", currentBalance, savingsCurrency, prnBaseMinor, fxRateText, "Close savings principal", ct).ConfigureAwait(false);
                }

                await using var closeCmd = conn.CreateCommand();
                closeCmd.Transaction = tx;
                closeCmd.CommandText = """
                    UPDATE savings_profiles
                    SET status = 'SETTLED',
                        payout_account_id = @payout,
                        version = version + 1,
                        updated_at = @now
                    WHERE account_id = @aid;
                    """;
                closeCmd.Parameters.AddWithValue("@payout", (object?)request.PayoutAccountId ?? DBNull.Value);
                closeCmd.Parameters.AddWithValue("@now", now);
                closeCmd.Parameters.AddWithValue("@aid", request.SavingsAccountId);
                await closeCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            else
            {
                // RolloverPrincipalOnly or RolloverPrincipalAndInterest: advance start/maturity dates
                var nextPrincipal = request.Mode == SavingsSettlementMode.RolloverPrincipalAndInterest
                    ? Math.Max(0L, currentBalance) + request.ActualInterestMinor
                    : Math.Max(0L, currentBalance);
                var nextMaturity = termMonths > 0
                    ? settleDate.AddMonths(termMonths).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : null;

                await using var rollCmd = conn.CreateCommand();
                rollCmd.Transaction = tx;
                rollCmd.CommandText = """
                    UPDATE savings_profiles
                    SET principal_minor = @principal,
                        start_date = @start,
                        maturity_date = @maturity,
                        status = 'ACTIVE',
                        version = version + 1,
                        updated_at = @now
                    WHERE account_id = @aid;
                    """;
                rollCmd.Parameters.AddWithValue("@principal", nextPrincipal);
                rollCmd.Parameters.AddWithValue("@start", request.SettlementDate);
                rollCmd.Parameters.AddWithValue("@maturity", (object?)nextMaturity ?? DBNull.Value);
                rollCmd.Parameters.AddWithValue("@now", now);
                rollCmd.Parameters.AddWithValue("@aid", request.SavingsAccountId);
                await rollCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to settle savings account {AccountId}.", request.SavingsAccountId);
            return Result<Unit>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public long CalculateSavingsMaturityInterest(long principalMinor, decimal annualRatePercent, int termDays) =>
        ComputeSavingsMaturityInterest(principalMinor, annualRatePercent, termDays);

    public static long ComputeSavingsMaturityInterest(long principalMinor, decimal annualRatePercent, int termDays)
    {
        if (principalMinor <= 0 || annualRatePercent <= 0m || termDays <= 0)
        {
            return 0L;
        }

        var interest = principalMinor * (annualRatePercent / 100m) * termDays / 365m;
        return (long)Math.Round(interest, MidpointRounding.AwayFromZero);
    }

    private static async Task<Dictionary<string, decimal>> LoadLatestFxRatesAsync(Microsoft.Data.Sqlite.SqliteConnection conn, CancellationToken ct)
    {
        var baseCurrency = await FxRateService.ReadBaseCurrencyAsync(conn, null, ct).ConfigureAwait(false);
        return await FxRateService.LoadLatestRatesMapAsync(conn, null, baseCurrency, ct).ConfigureAwait(false);
    }

    private static long ConvertToBaseMinor(long amountMinor, string currency, string baseCurrency, IReadOnlyDictionary<string, decimal> fxRates)
    {
        if (string.Equals(currency, baseCurrency, StringComparison.OrdinalIgnoreCase)) return amountMinor;
        var rate = fxRates.TryGetValue(currency, out var r) && r > 0m
            ? r
            : LedgerVault.Domain.Primitives.CurrencyConverter.GetDefaultMajorRate(currency, baseCurrency);
        return LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(amountMinor, currency, baseCurrency, rate);
    }

    private static string ToDbRolloverMode(SavingsRolloverMode mode) => mode switch
    {
        SavingsRolloverMode.PrincipalOnly => "PRINCIPAL_ONLY",
        SavingsRolloverMode.PrincipalAndInterest => "PRINCIPAL_AND_INTEREST",
        _ => "NONE"
    };

    private static SavingsRolloverMode ParseRolloverMode(string raw) => raw.ToUpperInvariant() switch
    {
        "PRINCIPAL_ONLY" => SavingsRolloverMode.PrincipalOnly,
        "PRINCIPAL_AND_INTEREST" => SavingsRolloverMode.PrincipalAndInterest,
        _ => SavingsRolloverMode.None
    };

    private static async Task<Dictionary<string, SavingsProfileSummary>> LoadSavingsProfilesAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        CancellationToken ct)
    {
        var map = new Dictionary<string, SavingsProfileSummary>(StringComparer.Ordinal);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT account_id, principal_minor, annual_rate_text, early_rate_text,
                   term_months, start_date, maturity_date, rollover_mode, payout_account_id, status
            FROM savings_profiles;
            """;
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var aid = r.GetString(0);
            var apr = decimal.TryParse(r.GetString(2), NumberStyles.Number, CultureInfo.InvariantCulture, out var p1) ? p1 : 0m;
            var early = decimal.TryParse(r.GetString(3), NumberStyles.Number, CultureInfo.InvariantCulture, out var p2) ? p2 : 0.1m;
            map[aid] = new SavingsProfileSummary(
                AccountId: aid,
                PrincipalMinor: r.GetInt64(1),
                AnnualRatePercent: apr,
                EarlyRatePercent: early,
                TermMonths: r.GetInt32(4),
                StartDate: r.GetString(5),
                MaturityDate: r.IsDBNull(6) ? null : r.GetString(6),
                RolloverMode: ParseRolloverMode(r.GetString(7)),
                PayoutAccountId: r.IsDBNull(8) ? null : r.GetString(8),
                Status: r.GetString(9),
                ExpectedInterestMinor: 0,
                DaysUntilMaturity: null);
        }
        return map;
    }

    private static async Task<string> EnsureIncomeOffsetAccountAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        string currency,
        int exponent,
        string now,
        CancellationToken ct)
    {
        await using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM accounts WHERE type = 'INCOME' AND UPPER(currency) = UPPER(@cur) LIMIT 1;";
            find.Parameters.AddWithValue("@cur", currency);
            if (await find.ExecuteScalarAsync(ct).ConfigureAwait(false) is string existingId)
            {
                return existingId;
            }
        }

        var id = $"sys-income-{currency.ToLowerInvariant()}";
        await using (var ins = conn.CreateCommand())
        {
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT OR IGNORE INTO accounts (id, name, type, sub_type, currency, currency_exponent, is_liquid, is_archived, version, created_at, updated_at)
                VALUES (@id, @name, 'INCOME', 'CASH', @cur, @exp, 0, 0, 1, @now, @now);
                """;
            ins.Parameters.AddWithValue("@id", id);
            ins.Parameters.AddWithValue("@name", $"Income ({currency.ToUpperInvariant()})");
            ins.Parameters.AddWithValue("@cur", currency.ToUpperInvariant());
            ins.Parameters.AddWithValue("@exp", exponent);
            ins.Parameters.AddWithValue("@now", now);
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        return id;
    }

    private static async Task<string> EnsureInterestIncomeCategoryAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        CancellationToken ct)
    {
        const string stableId = "cat-income-interest";
        await using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM categories WHERE id = @id OR (kind = 'INCOME' AND (LOWER(name) LIKE '%lãi%' OR LOWER(name) LIKE '%interest%')) LIMIT 1;";
            find.Parameters.AddWithValue("@id", stableId);
            if (await find.ExecuteScalarAsync(ct).ConfigureAwait(false) is string existingId)
            {
                return existingId;
            }
        }

        await using (var ins = conn.CreateCommand())
        {
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT OR IGNORE INTO categories (id, parent_id, name, kind, is_essential, icon_key, color_token, sort_order)
                VALUES (@id, NULL, 'Lãi tiết kiệm', 'INCOME', 0, 'Savings', 'Brush.Status.Income', 90);
                """;
            ins.Parameters.AddWithValue("@id", stableId);
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        return stableId;
    }

    private static async Task InsertEntryAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        string entryId,
        string entryDate,
        string description,
        string entryType,
        string? notes,
        string? importHash,
        string now,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO journal_entries (id, entry_date, description, status, entry_type, notes, import_hash, version, created_at, updated_at)
            VALUES (@id, @date, @desc, 'POSTED', @type, @notes, @hash, 1, @now, @now);
            """;
        cmd.Parameters.AddWithValue("@id", entryId);
        cmd.Parameters.AddWithValue("@date", entryDate);
        cmd.Parameters.AddWithValue("@desc", description);
        cmd.Parameters.AddWithValue("@type", entryType);
        cmd.Parameters.AddWithValue("@notes", (object?)notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@hash", (object?)importHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@now", now);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertLineAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        string entryId,
        string accountId,
        string? categoryId,
        string direction,
        long amountMinor,
        string currency,
        long baseAmountMinor,
        string exchangeRateSnapshot,
        string memo,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO journal_lines (id, entry_id, account_id, category_id, direction, amount_minor, currency, base_amount_minor, exchange_rate_snapshot, memo)
            VALUES (@id, @eid, @aid, @cid, @dir, @amt, @cur, @base_amt, @rate, @memo);
            """;
        cmd.Parameters.AddWithValue("@id", $"jl_{Guid.NewGuid():N}");
        cmd.Parameters.AddWithValue("@eid", entryId);
        cmd.Parameters.AddWithValue("@aid", accountId);
        cmd.Parameters.AddWithValue("@cid", (object?)categoryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@dir", direction);
        cmd.Parameters.AddWithValue("@amt", amountMinor);
        cmd.Parameters.AddWithValue("@cur", currency.ToUpperInvariant());
        cmd.Parameters.AddWithValue("@base_amt", baseAmountMinor);
        cmd.Parameters.AddWithValue("@rate", exchangeRateSnapshot);
        cmd.Parameters.AddWithValue("@memo", memo);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
