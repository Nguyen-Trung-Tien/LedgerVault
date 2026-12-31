using LedgerVault.Application.Common;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;

namespace LedgerVault.Application.Interfaces;

// ── Slice 4: Bank Statement Import & Auto-Rule Engine ─────────────────────────

public sealed record CsvColumnMapping(
    string Delimiter = ",",
    int DateColumnIndex = 0,
    int DescriptionColumnIndex = 1,
    int AmountColumnIndex = 2,
    int SkipHeaderRows = 1,
    string EncodingName = "utf-8",
    string DecimalSeparator = ".",
    int? RefCodeColumnIndex = null);

public sealed record ImportTemplateRecord(
    string Id,
    string Name,
    string Delimiter,
    string Encoding,
    string DateFormat,
    string DecimalSeparator,
    CsvColumnMapping ColumnMapping,
    int SkipHeaderRows);

public sealed record SaveImportTemplateRequest(
    string VaultId,
    string? TemplateId,
    string Name,
    string DateFormat,
    CsvColumnMapping ColumnMapping);

public sealed record ImportPreviewRow(
    int RowNumber,
    string EntryDate,
    string Description,
    long AmountMinor,
    string Currency,
    string ImportHash,
    bool IsDuplicate,
    string? MatchedCategoryId,
    string? MatchedCategoryName,
    string? ErrorReason,
    bool IsInflow = false,
    string? RefCode = null);

public sealed record ImportPreviewResult(
    string SourceFileName,
    string SourceFileSha256,
    int TotalRows,
    int ValidRows,
    int DuplicateRows,
    int ErrorRows,
    IReadOnlyList<ImportPreviewRow> Rows);

public sealed record ImportCommitResult(
    string BatchId,
    int ImportedRows,
    int SkippedDuplicates,
    int ErrorRows);

public sealed record SaveAutoRuleRequest(
    string VaultId,
    string? RuleId,
    string Name,
    int Priority,
    MatchField MatchField,
    MatchOperator MatchOperator,
    string MatchPattern,
    string TargetCategoryId,
    bool IsEnabled = true);

public interface IStatementImportService
{
    Task<Result<ImportPreviewResult>> PreviewCsvAsync(
        string vaultId,
        string filePath,
        CsvColumnMapping mapping,
        string currency = "VND",
        CancellationToken ct = default,
        string? targetAccountId = null);

    Task<Result<ImportCommitResult>> CommitImportAsync(
        string vaultId,
        string targetAccountId,
        string offsetAccountId,
        ImportPreviewResult preview,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default);

    Task<Result<int>> RollbackImportBatchAsync(
        string vaultId,
        string batchId,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<AutoRule>>> ListAutoRulesAsync(string vaultId, CancellationToken ct = default);
    Task<Result<AutoRule>> SaveAutoRuleAsync(SaveAutoRuleRequest request, CancellationToken ct = default);
    Task<Result<Unit>> DeleteAutoRuleAsync(string vaultId, string ruleId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<ImportTemplateRecord>>> ListImportTemplatesAsync(string vaultId, CancellationToken ct = default);
    Task<Result<ImportTemplateRecord>> SaveImportTemplateAsync(SaveImportTemplateRequest request, CancellationToken ct = default);
    Task<Result<Unit>> DeleteImportTemplateAsync(string vaultId, string templateId, CancellationToken ct = default);
}

// ── Slice 5: Envelope Budgeting & Burn Rate ───────────────────────────────────

public sealed record BudgetEnvelopeStatus(
    string EnvelopeId,
    string MonthKey,
    string CategoryId,
    string CategoryName,
    long AllocatedMinor,
    bool RolloverEnabled,
    long RolloverCarryMinor,
    long EffectiveBudgetMinor,
    long SpentMinor,
    long RemainingMinor,
    long DailyBurnRateMinor,
    long ProjectedMonthEndMinor,
    decimal UsagePercent,
    string AlertLevel);

public sealed record MonthBudgetOverview(
    string MonthKey,
    string BaseCurrency,
    long TotalAllocatedMinor,
    long TotalSpentMinor,
    long TotalRemainingMinor,
    int DayOfMonth,
    int DaysInMonth,
    IReadOnlyList<BudgetEnvelopeStatus> Envelopes,
    IReadOnlyList<Category> UnallocatedCategories);

public interface IBudgetService
{
    Task<Result<MonthBudgetOverview>> GetMonthOverviewAsync(
        string vaultId,
        string monthKey,
        CancellationToken ct = default);

    Task<Result<Unit>> UpsertEnvelopeAsync(
        string vaultId,
        string monthKey,
        string categoryId,
        long allocatedMinor,
        bool rolloverEnabled,
        CancellationToken ct = default);

    Task<Result<int>> RolloverMonthAsync(
        string vaultId,
        string fromMonthKey,
        CancellationToken ct = default);

    Task<Result<Unit>> DeleteEnvelopeAsync(
        string vaultId,
        string envelopeId,
        CancellationToken ct = default);
}

// ── Slice 6: Recurring & Subscription Radar ───────────────────────────────────

public sealed record RecurringRuleOverview(
    RecurringRule Rule,
    string DueBucket,
    int DaysUntilDue,
    long AmountMinor,
    string Currency,
    string FromAccountId,
    string ToAccountId,
    string? CategoryId);

public sealed record RecurringDashboardSummary(
    string BaseCurrency,
    long AnnualizedMonthlyMinor,
    long AnnualizedYearlyMinor,
    int OverdueCount,
    int DueSoonCount,
    IReadOnlyList<RecurringRuleOverview> Rules);

public sealed record SaveRecurringRuleRequest(
    string VaultId,
    string? RuleId,
    string Name,
    RecurringFrequency Frequency,
    int IntervalCount,
    int DayOfMonth,
    string NextDueDate,
    int RemindDaysBefore,
    long AmountMinor,
    string Currency,
    string FromAccountId,
    string ToAccountId,
    string? CategoryId,
    bool IsActive = true);

public interface IRecurringService
{
    Task<Result<RecurringDashboardSummary>> GetSummaryAsync(string vaultId, CancellationToken ct = default);
    Task<Result<RecurringRule>> SaveRuleAsync(SaveRecurringRuleRequest request, CancellationToken ct = default);
    Task<Result<JournalEntry>> PostOccurrenceAsync(string vaultId, string ruleId, CancellationToken ct = default);
    Task<Result<RecurringRule>> SkipOccurrenceAsync(string vaultId, string ruleId, CancellationToken ct = default);
    Task<Result<Unit>> DeleteRuleAsync(string vaultId, string ruleId, CancellationToken ct = default);
}
