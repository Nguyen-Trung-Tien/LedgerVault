using LedgerVault.Domain.Enums;

namespace LedgerVault.Domain.Entities;

public sealed record VaultMetadata(
    string Id,
    string Name,
    string BaseCurrency,
    int BaseCurrencyExponent,
    string CreatedAt,
    string UpdatedAt);

public sealed record Account(
    string Id,
    string Name,
    AccountType Type,
    AccountSubType SubType,
    string Currency,
    int CurrencyExponent,
    bool IsLiquid,
    bool IsArchived,
    int Version,
    string CreatedAt,
    string UpdatedAt);

public sealed record Category(
    string Id,
    string? ParentId,
    string Name,
    CategoryKind Kind,
    bool IsEssential,
    string? IconKey,
    string? ColorToken,
    int SortOrder);

public sealed record JournalEntry(
    string Id,
    string EntryDate,
    string Description,
    EntryStatus Status,
    EntryType EntryType,
    string? ReversedEntryId,
    string? ImportBatchId,
    string? RecurringRuleId,
    string? ImportHash,
    string? Notes,
    int Version,
    string CreatedAt,
    string UpdatedAt);

public sealed record JournalLine(
    string Id,
    string EntryId,
    string AccountId,
    string? CategoryId,
    LineDirection Direction,
    long AmountMinor,
    string Currency,
    long BaseAmountMinor,
    string ExchangeRateSnapshot,
    string? Memo);

public sealed record BudgetEnvelope(
    string Id,
    string MonthKey,
    string CategoryId,
    long AllocatedMinor,
    bool RolloverEnabled,
    long RolloverCarryMinor,
    int Version);

public sealed record DebtProfile(
    string AccountId,
    long CreditLimitMinor,
    int StatementDay,
    int DueDay,
    string AnnualInterestRateText,
    long MinimumPaymentMinor,
    int TotalInstallments,
    int PaidInstallments,
    string? MaturityDate);

public sealed record AssetValuation(
    string Id,
    string AccountId,
    string ValuationDate,
    string QuantityText,
    long UnitPriceMinor,
    long TotalValueMinor,
    ValuationSource Source);

public sealed record RecurringRule(
    string Id,
    string Name,
    RecurringFrequency Frequency,
    int IntervalCount,
    int DayOfMonth,
    string NextDueDate,
    int RemindDaysBefore,
    string EntryTemplateJson,
    bool IsActive,
    int Version);

public sealed record AutoRule(
    string Id,
    string Name,
    int Priority,
    MatchField MatchField,
    MatchOperator MatchOperator,
    string MatchPattern,
    string TargetCategoryId,
    string? TargetTagsJson,
    bool IsEnabled);

public sealed record ImportTemplate(
    string Id,
    string Name,
    string Delimiter,
    string Encoding,
    string DateFormat,
    string DecimalSeparator,
    string ColumnMapJson,
    int SkipHeaderRows);

public sealed record ImportBatch(
    string Id,
    string TemplateId,
    string SourceFileName,
    string SourceFileSha256,
    int TotalRows,
    int ImportedRows,
    int SkippedDuplicates,
    int ErrorRows,
    string ImportedAt);

public sealed record Receipt(
    string Id,
    string EntryId,
    string RelativePath,
    string OriginalMime,
    long OriginalSizeBytes,
    long StoredSizeBytes,
    string Sha256,
    bool IsEncrypted,
    string CreatedAt);

public sealed record ForecastScenario(
    string Id,
    string Name,
    int HorizonMonths,
    long SafetyBufferMinor,
    bool IsBaseline,
    string UpdatedAt);

public sealed record ScenarioItem(
    string Id,
    string ScenarioId,
    string Name,
    ScenarioItemKind Kind,
    long AmountMinor,
    string StartMonth,
    int DurationMonths);

public sealed record AuditLog(
    string Id,
    string OccurredAt,
    string EventCode,
    string EntityType,
    string? EntityId,
    string? MetadataJson);

public sealed record SchemaMigration(
    int Version,
    string Name,
    string AppliedAt,
    string ChecksumSha256);
