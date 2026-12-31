using LedgerVault.Application.Common;

namespace LedgerVault.Application.Interfaces;

public sealed record ExchangeRateRecord(
    string Id,
    string BaseCurrency,
    string QuoteCurrency,
    decimal Rate,
    string AsOfDate,
    string Source,
    string CreatedAt);

public sealed record FxConversionResult(
    long BaseAmountMinor,
    decimal MajorRate,
    string RateText,
    string BaseCurrency);

/// <summary>
/// Canonical FX rate lookup &amp; persistence service (strictly major-per-major convention).
/// </summary>
public interface IFxRateService
{
    Task<Result<decimal>> GetLatestRateAsync(
        string vaultId,
        string quoteCurrency,
        string baseCurrency,
        CancellationToken ct = default);

    Task<Result<IReadOnlyDictionary<string, decimal>>> GetLatestRatesForBaseAsync(
        string vaultId,
        string baseCurrency,
        CancellationToken ct = default);

    Task<Result<FxConversionResult>> ConvertToBaseAsync(
        string vaultId,
        long amountMinor,
        string currency,
        decimal? overrideMajorRate = null,
        CancellationToken ct = default);

    Task<Result<ExchangeRateRecord>> UpsertRateAsync(
        string vaultId,
        string quoteCurrency,
        string baseCurrency,
        decimal majorRate,
        string? asOfDate = null,
        string source = "MANUAL",
        CancellationToken ct = default);
}
