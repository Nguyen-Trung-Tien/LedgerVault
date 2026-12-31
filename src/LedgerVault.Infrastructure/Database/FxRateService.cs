using System.Globalization;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Primitives;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class FxRateService(
    ISqliteConnectionFactory connectionFactory,
    ILogger<FxRateService> logger) : IFxRateService
{
    public async Task<Result<decimal>> GetLatestRateAsync(
        string vaultId,
        string quoteCurrency,
        string baseCurrency,
        CancellationToken ct = default)
    {
        if (string.Equals(quoteCurrency, baseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return Result<decimal>.Ok(1m);
        }

        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<decimal>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        await using var conn = connResult.Value;
        var rate = await ResolveRateAsync(conn, null, quoteCurrency, baseCurrency, ct).ConfigureAwait(false);
        return Result<decimal>.Ok(rate);
    }

    public async Task<Result<IReadOnlyDictionary<string, decimal>>> GetLatestRatesForBaseAsync(
        string vaultId,
        string baseCurrency,
        CancellationToken ct = default)
    {
        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<IReadOnlyDictionary<string, decimal>>.Fail(
                connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        await using var conn = connResult.Value;
        var rates = await LoadLatestRatesMapAsync(conn, null, baseCurrency, ct).ConfigureAwait(false);
        return Result<IReadOnlyDictionary<string, decimal>>.Ok(rates);
    }

    public async Task<Result<FxConversionResult>> ConvertToBaseAsync(
        string vaultId,
        long amountMinor,
        string currency,
        decimal? overrideMajorRate = null,
        CancellationToken ct = default)
    {
        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<FxConversionResult>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        await using var conn = connResult.Value;
        var baseCurrency = await ReadBaseCurrencyAsync(conn, null, ct).ConfigureAwait(false);
        var cur = currency.Trim().ToUpperInvariant();

        if (string.Equals(cur, baseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return Result<FxConversionResult>.Ok(new FxConversionResult(amountMinor, 1m, "1", baseCurrency));
        }

        decimal rate;
        if (overrideMajorRate is > 0m)
        {
            rate = overrideMajorRate.Value;
        }
        else
        {
            rate = await ResolveRateAsync(conn, null, cur, baseCurrency, ct).ConfigureAwait(false);
        }

        var baseMinor = CurrencyConverter.ConvertMinor(amountMinor, cur, baseCurrency, rate);
        return Result<FxConversionResult>.Ok(
            new FxConversionResult(baseMinor, rate, CurrencyConverter.FormatRate(rate), baseCurrency));
    }

    public async Task<Result<ExchangeRateRecord>> UpsertRateAsync(
        string vaultId,
        string quoteCurrency,
        string baseCurrency,
        decimal majorRate,
        string? asOfDate = null,
        string source = "MANUAL",
        CancellationToken ct = default)
    {
        if (majorRate <= 0m)
        {
            return ErrorCatalog.FailField<ExchangeRateRecord>(ErrorCodes.ValidationInvalidAmount, "majorRate");
        }

        var q = quoteCurrency.Trim().ToUpperInvariant();
        var b = baseCurrency.Trim().ToUpperInvariant();
        var date = string.IsNullOrWhiteSpace(asOfDate)
            ? DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : asOfDate.Trim();
        var now = DateTimeOffset.UtcNow.ToString("O");
        var id = $"fx_{Guid.NewGuid():N}";
        var rateText = CurrencyConverter.FormatRate(majorRate);

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<ExchangeRateRecord>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var conn = connResult.Value;
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            await InsertRateInternalAsync(conn, tx, id, b, q, rateText, date, source, now, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);

            return Result<ExchangeRateRecord>.Ok(new ExchangeRateRecord(id, b, q, majorRate, date, source, now));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to upsert exchange rate {Quote}/{Base}.", q, b);
            return ErrorCatalog.Fail<ExchangeRateRecord>(ErrorCodes.InternalUnexpected);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    /// <summary>
    /// Internal SQLite helper usable inside an existing connection/transaction to resolve the canonical major-per-major rate.
    /// </summary>
    internal static async Task<decimal> ResolveRateAsync(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string quoteCurrency,
        string baseCurrency,
        CancellationToken ct)
    {
        var q = quoteCurrency.Trim().ToUpperInvariant();
        var b = baseCurrency.Trim().ToUpperInvariant();
        if (string.Equals(q, b, StringComparison.Ordinal))
        {
            return 1m;
        }

        // 1. Direct lookup in exchange_rates
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT rate_text
                FROM exchange_rates
                WHERE UPPER(quote_currency) = @q AND UPPER(base_currency) = @b
                ORDER BY as_of_date DESC, created_at DESC
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("@q", q);
            cmd.Parameters.AddWithValue("@b", b);
            if (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string raw
                && CurrencyConverter.TryParsePositiveRate(raw, out var directRate))
            {
                return directRate;
            }
        }

        // 2. Inverse lookup in exchange_rates (1 base = R quote => 1 quote = 1/R base)
        await using (var invCmd = conn.CreateCommand())
        {
            invCmd.Transaction = tx;
            invCmd.CommandText = """
                SELECT rate_text
                FROM exchange_rates
                WHERE UPPER(quote_currency) = @b AND UPPER(base_currency) = @q
                ORDER BY as_of_date DESC, created_at DESC
                LIMIT 1;
                """;
            invCmd.Parameters.AddWithValue("@q", q);
            invCmd.Parameters.AddWithValue("@b", b);
            if (await invCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string rawInv
                && CurrencyConverter.TryParsePositiveRate(rawInv, out var invRate))
            {
                return 1m / invRate;
            }
        }

        // 3. Fallback to system default major-per-major rate
        return CurrencyConverter.GetDefaultMajorRate(q, b);
    }

    internal static async Task<Dictionary<string, decimal>> LoadLatestRatesMapAsync(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string baseCurrency,
        CancellationToken ct)
    {
        var b = baseCurrency.Trim().ToUpperInvariant();
        var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase) { [b] = 1m };

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT UPPER(quote_currency), UPPER(base_currency), rate_text
            FROM exchange_rates
            ORDER BY as_of_date DESC, created_at DESC;
            """;
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var q = reader.GetString(0);
            var rb = reader.GetString(1);
            if (!CurrencyConverter.TryParsePositiveRate(reader.GetString(2), out var rate))
            {
                continue;
            }

            if (string.Equals(rb, b, StringComparison.OrdinalIgnoreCase) && !map.ContainsKey(q))
            {
                map[q] = rate;
            }
            else if (string.Equals(q, b, StringComparison.OrdinalIgnoreCase) && !map.ContainsKey(rb))
            {
                map[rb] = 1m / rate;
            }
        }

        return map;
    }

    internal static async Task<string> ReadBaseCurrencyAsync(
        SqliteConnection conn,
        SqliteTransaction? tx,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT base_currency FROM vault_metadata LIMIT 1;";
        var raw = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
        return string.IsNullOrWhiteSpace(raw) ? "VND" : raw.Trim().ToUpperInvariant();
    }

    internal static async Task RecordTransactionRateIfForeignAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string quoteCurrency,
        string baseCurrency,
        decimal majorRate,
        string entryDate,
        string nowIso,
        CancellationToken ct)
    {
        var q = quoteCurrency.Trim().ToUpperInvariant();
        var b = baseCurrency.Trim().ToUpperInvariant();
        if (string.Equals(q, b, StringComparison.Ordinal) || majorRate <= 0m)
        {
            return;
        }

        await InsertRateInternalAsync(
            conn,
            tx,
            $"fx_{Guid.NewGuid():N}",
            b,
            q,
            CurrencyConverter.FormatRate(majorRate),
            entryDate,
            "TRANSACTION",
            nowIso,
            ct).ConfigureAwait(false);
    }

    private static async Task InsertRateInternalAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string id,
        string baseCurrency,
        string quoteCurrency,
        string rateText,
        string asOfDate,
        string source,
        string nowIso,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO exchange_rates (id, base_currency, quote_currency, rate_text, as_of_date, source, created_at)
            VALUES (@id, @base, @quote, @rate, @as_of, @source, @now);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@base", baseCurrency);
        cmd.Parameters.AddWithValue("@quote", quoteCurrency);
        cmd.Parameters.AddWithValue("@rate", rateText);
        cmd.Parameters.AddWithValue("@as_of", asOfDate);
        cmd.Parameters.AddWithValue("@source", source);
        cmd.Parameters.AddWithValue("@now", nowIso);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
