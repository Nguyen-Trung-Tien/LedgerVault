using LedgerVault.Application.Common;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;

namespace LedgerVault.Application.Interfaces;

// ── Slice 7: Credit Card, Installment & Debt Manager ──────────────────────────

public sealed record DebtItemOverview(
    string AccountId,
    string AccountName,
    AccountSubType SubType,
    string Currency,
    long CurrentBalanceMinor,
    long CreditLimitMinor,
    long AvailableCreditMinor,
    int StatementDay,
    int DueDay,
    string NextStatementDate,
    string NextDueDate,
    decimal AnnualInterestRatePercent,
    long MinimumPaymentMinor,
    int TotalInstallments,
    int PaidInstallments);

public sealed record PayoffStrategyResult(
    string StrategyName,
    int MonthsToPayoff,
    long TotalInterestMinor,
    long TotalPaidMinor,
    bool IsUnpayable = false);

public sealed record DebtPayoffComparison(
    PayoffStrategyResult Snowball,
    PayoffStrategyResult Avalanche,
    long InterestSavedByAvalancheMinor,
    int MonthsSavedByAvalanche);

public sealed record DebtDashboardOverview(
    string BaseCurrency,
    long TotalDebtMinor,
    long TotalMinimumPaymentMinor,
    IReadOnlyList<DebtItemOverview> Debts,
    DebtPayoffComparison Comparison);

public sealed record UpsertDebtProfileRequest(
    string VaultId,
    string AccountId,
    long CreditLimitMinor,
    int StatementDay,
    int DueDay,
    decimal AnnualInterestRatePercent,
    long MinimumPaymentMinor,
    int TotalInstallments = 0,
    int PaidInstallments = 0,
    string? MaturityDate = null);

public sealed record RecordDebtPaymentRequest(
    string VaultId,
    string DebtAccountId,
    string PaymentAccountId,
    long PrincipalMinor,
    long InterestMinor,
    string Currency,
    string EntryDate,
    string? InterestExpenseAccountId = null,
    bool IncrementInstallment = false,
    string? Notes = null);

public interface IDebtService
{
    Task<Result<DebtDashboardOverview>> GetOverviewAsync(
        string vaultId,
        long extraMonthlyPaymentMinor = 0,
        CancellationToken ct = default);

    Task<Result<Unit>> UpsertDebtProfileAsync(
        UpsertDebtProfileRequest request,
        CancellationToken ct = default);

    Task<Result<Unit>> DeleteDebtProfileAsync(
        string vaultId,
        string accountId,
        CancellationToken ct = default);

    Task<Result<JournalEntry>> RecordDebtPaymentAsync(
        RecordDebtPaymentRequest request,
        CancellationToken ct = default);
}

// ── Slice 8: Net Worth & Asset Tracker ────────────────────────────────────────

public sealed record AssetAllocationItem(
    string CategoryLabel,
    long TotalMinor,
    decimal SharePercent,
    string BrushKey);

public enum SavingsRolloverMode
{
    None,
    PrincipalOnly,
    PrincipalAndInterest
}

public enum SavingsSettlementMode
{
    Withdraw,
    RolloverPrincipalOnly,
    RolloverPrincipalAndInterest,
    EarlySettle
}

public sealed record SavingsProfileSummary(
    string AccountId,
    long PrincipalMinor,
    decimal AnnualRatePercent,
    decimal EarlyRatePercent,
    int TermMonths,
    string StartDate,
    string? MaturityDate,
    SavingsRolloverMode RolloverMode,
    string? PayoutAccountId,
    string Status,
    long ExpectedInterestMinor,
    int? DaysUntilMaturity);

public sealed record UpsertSavingsProfileRequest(
    string VaultId,
    string AccountId,
    long PrincipalMinor,
    decimal AnnualRatePercent,
    decimal EarlyRatePercent,
    int TermMonths,
    string StartDate,
    SavingsRolloverMode RolloverMode = SavingsRolloverMode.None,
    string? PayoutAccountId = null);

public sealed record SettleSavingsRequest(
    string VaultId,
    string SavingsAccountId,
    string SettlementDate,
    SavingsSettlementMode Mode,
    long ActualInterestMinor,
    string? PayoutAccountId = null,
    string? Notes = null);

public sealed record AssetHoldingOverview(
    string AccountId,
    string AccountName,
    AccountSubType SubType,
    string Currency,
    long BookValueMinor,
    long LatestValuationMinor,
    long UnrealizedPnlMinor,
    string LastValuationDate,
    string QuantityText,
    long UnitPriceMinor,
    SavingsProfileSummary? SavingsProfile = null);

public sealed record AssetPortfolioOverview(
    string BaseCurrency,
    long TotalPortfolioMinor,
    long TotalUnrealizedPnlMinor,
    IReadOnlyList<AssetAllocationItem> Allocations,
    IReadOnlyList<AssetHoldingOverview> Holdings,
    long TotalExpectedSavingsInterestMinor = 0);

public interface IAssetService
{
    Task<Result<AssetPortfolioOverview>> GetPortfolioAsync(string vaultId, CancellationToken ct = default);

    Task<Result<AssetValuation>> RecordValuationAsync(
        string vaultId,
        string accountId,
        string valuationDate,
        decimal quantity,
        long unitPriceMinor,
        ValuationSource source = ValuationSource.Manual,
        CancellationToken ct = default);

    Task<Result<Unit>> DeleteValuationsAsync(
        string vaultId,
        string accountId,
        CancellationToken ct = default);

    Task<Result<Unit>> UpsertSavingsProfileAsync(
        UpsertSavingsProfileRequest request,
        CancellationToken ct = default);

    Task<Result<Unit>> DeleteSavingsProfileAsync(
        string vaultId,
        string accountId,
        CancellationToken ct = default);

    Task<Result<Unit>> SettleSavingsAsync(
        SettleSavingsRequest request,
        CancellationToken ct = default);

    long CalculateSavingsMaturityInterest(long principalMinor, decimal annualRatePercent, int termDays);
}

// ── Slice 9: Cashflow Forecast & What-If Simulator ────────────────────────────

public sealed record ForecastMonthPoint(
    string MonthKey,
    long StartingBalanceMinor,
    long ExpectedIncomeMinor,
    long ExpectedExpenseMinor,
    long WhatIfNetMinor,
    long EndingBalanceMinor,
    bool IsNegative,
    bool IsBelowSafetyBuffer);

public sealed record ForecastSimulationResult(
    string ScenarioId,
    string ScenarioName,
    string BaseCurrency,
    int HorizonMonths,
    long SafetyBufferMinor,
    long CurrentLiquidMinor,
    int NegativeMonthsCount,
    int BelowBufferMonthsCount,
    IReadOnlyList<ScenarioItem> Items,
    IReadOnlyList<ForecastMonthPoint> Months);

public sealed record ForecastScenarioSummary(
    string Id,
    string Name,
    int HorizonMonths,
    long SafetyBufferMinor,
    bool IsBaseline,
    string UpdatedAt);

public interface IForecastService
{
    Task<Result<IReadOnlyList<ForecastScenarioSummary>>> ListScenariosAsync(
        string vaultId,
        CancellationToken ct = default);

    Task<Result<ForecastScenarioSummary>> CreateScenarioAsync(
        string vaultId,
        string name,
        int horizonMonths = 6,
        long safetyBufferMinor = 0,
        CancellationToken ct = default);

    Task<Result<Unit>> DeleteScenarioAsync(
        string vaultId,
        string scenarioId,
        CancellationToken ct = default);

    Task<Result<ForecastSimulationResult>> SimulateAsync(
        string vaultId,
        int horizonMonths = 6,
        long safetyBufferMinor = 0,
        IReadOnlySet<string>? disabledItemIds = null,
        CancellationToken ct = default,
        string? scenarioId = null);

    Task<Result<ScenarioItem>> AddScenarioItemAsync(
        string vaultId,
        string name,
        ScenarioItemKind kind,
        long amountMinor,
        string startMonth,
        int durationMonths,
        CancellationToken ct = default,
        string? scenarioId = null);

    Task<Result<Unit>> DeleteScenarioItemAsync(string vaultId, string itemId, CancellationToken ct = default);
}

// ── Slice 10: Receipt Vault (Encrypted AES-256-GCM + LRU <= 20 MB) ───────────

public interface IReceiptVaultService
{
    long CurrentCacheBytes { get; }

    Task<Result<IReadOnlyList<Receipt>>> ListReceiptsAsync(string vaultId, string? entryId = null, CancellationToken ct = default);

    Task<Result<Receipt>> StoreReceiptAsync(
        string vaultId,
        string entryId,
        string sourceFilePath,
        CancellationToken ct = default);

    Task<Result<byte[]>> DecryptReceiptBytesAsync(
        string vaultId,
        string receiptId,
        CancellationToken ct = default);

    Task<Result<Unit>> DeleteReceiptAsync(string vaultId, string receiptId, CancellationToken ct = default);
    void ClearMemoryCache();
}
