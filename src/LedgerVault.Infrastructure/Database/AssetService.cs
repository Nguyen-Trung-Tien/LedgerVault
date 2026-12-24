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
                    ORDER BY valuation_date DESC;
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

            var holdings = new List<AssetHoldingOverview>();
            var assetAccounts = accRes.Value.Where(a => a.Account.Type == AccountType.Asset).ToList();

            foreach (var acc in assetAccounts)
            {
                var book = acc.CurrentBalanceMinor;
                var hasVal = latestVal.TryGetValue(acc.Account.Id, out var val);
                var marketVal = hasVal ? val.TotalVal : book;
                var pnl = marketVal - book;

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
                    UnitPriceMinor: hasVal ? val.UnitPrice : marketVal));
            }

            var fxRates = await LoadLatestFxRatesAsync(conn, ct).ConfigureAwait(false);
            var totalPortfolio = holdings.Sum(h => ConvertToBaseMinor(Math.Max(0L, h.LatestValuationMinor), h.Currency, baseCurrency, fxRates));
            var totalPnl = holdings.Sum(h => ConvertToBaseMinor(h.UnrealizedPnlMinor, h.Currency, baseCurrency, fxRates));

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
                Holdings: holdings));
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
        var qtyText = quantity.ToString("0.####", CultureInfo.InvariantCulture);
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

    public long CalculateSavingsMaturityInterest(long principalMinor, decimal annualRatePercent, int termDays)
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
        var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT currency, exchange_rate_snapshot FROM journal_lines WHERE exchange_rate_snapshot != '1' ORDER BY rowid DESC;";
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var cur = r.GetString(0);
            if (!rates.ContainsKey(cur)
                && decimal.TryParse(r.GetString(1), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                && parsed > 0m)
            {
                rates[cur] = parsed;
            }
        }
        return rates;
    }

    private static long ConvertToBaseMinor(long amountMinor, string currency, string baseCurrency, IReadOnlyDictionary<string, decimal> fxRates)
    {
        if (string.Equals(currency, baseCurrency, StringComparison.OrdinalIgnoreCase)) return amountMinor;
        if (!fxRates.TryGetValue(currency, out var rate) || rate <= 0m)
        {
            rate = string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase) && string.Equals(baseCurrency, "VND", StringComparison.OrdinalIgnoreCase)
                ? 25000m
                : string.Equals(currency, "VND", StringComparison.OrdinalIgnoreCase) && string.Equals(baseCurrency, "USD", StringComparison.OrdinalIgnoreCase)
                    ? 0.00004m
                    : 1m;
        }
        var srcScale = string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase) ? 100m : 1m;
        var dstScale = string.Equals(baseCurrency, "USD", StringComparison.OrdinalIgnoreCase) ? 100m : 1m;
        return (long)Math.Round((amountMinor / srcScale) * rate * dstScale, MidpointRounding.AwayFromZero);
    }
}
