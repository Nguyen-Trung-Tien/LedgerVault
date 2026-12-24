using LedgerVault.Application.Common;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;

namespace LedgerVault.Application.Interfaces;

public sealed record MonthlyCashflowSnapshot(
    string MonthKey,
    long IncomeMinor,
    long ExpenseMinor,
    long NetMinor,
    long CumulativeNetWorthMinor);

public sealed record ActionRailItem(
    string Kind,
    string Title,
    string Detail,
    string TargetPageTag,
    string Severity);

public sealed record FinancialHealthSnapshot(
    string BaseCurrency,
    int BaseCurrencyExponent,
    long NetWorthMinor,
    long TotalAssetsMinor,
    long LiquidAssetsMinor,
    long TotalLiabilitiesMinor,
    long MonthlyIncomeMinor,
    long MonthlyExpenseMinor,
    decimal RunwayMonths,
    decimal SavingsRatePercent,
    decimal DebtToIncomePercent,
    bool HasSufficientHistory,
    int HistoryMonthsCount,
    int UnreconciledEntriesCount,
    IReadOnlyList<MonthlyCashflowSnapshot> MonthlySeries,
    IReadOnlyList<ActionRailItem> ActionItems);

public interface IFinancialHealthService
{
    Task<Result<FinancialHealthSnapshot>> GetSnapshotAsync(
        string vaultId,
        int months = 6,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<long>>> GetAccountBalanceHistoryAsync(
        string vaultId,
        string accountId,
        int months = 6,
        CancellationToken ct = default);
}

public interface ICategoryService
{
    Task<Result<IReadOnlyList<Category>>> ListCategoriesAsync(
        string vaultId,
        CategoryKind? kind = null,
        CancellationToken ct = default);

    Task<Result<Category>> CreateCategoryAsync(
        string vaultId,
        string name,
        CategoryKind kind,
        bool isEssential = false,
        string? iconKey = null,
        CancellationToken ct = default,
        string? parentId = null);

    Task<Result<Category>> UpdateCategoryAsync(
        string vaultId,
        string categoryId,
        string name,
        CategoryKind kind,
        bool isEssential = false,
        string? iconKey = null,
        CancellationToken ct = default,
        string? parentId = null);

    Task<Result<Unit>> DeleteCategoryAsync(
        string vaultId,
        string categoryId,
        CancellationToken ct = default);
}

public sealed record BackupResult(
    string BackupFilePath,
    long SizeBytes,
    string CreatedAtUtc);

public sealed record BackupFileInfo(
    string FilePath,
    string FileName,
    long SizeBytes,
    string ModifiedAtUtc,
    string DisplaySummary);

public interface IBackupRestoreService
{
    Task<Result<BackupResult>> CreateEncryptedBackupAsync(
        string vaultId,
        string destinationFilePath,
        string backupPassword,
        CancellationToken ct = default);

    Task<Result<Unit>> RestoreEncryptedBackupAsync(
        string vaultId,
        string sourceBackupPath,
        string backupPassword,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<BackupFileInfo>>> ListBackupsAsync(
        string vaultId,
        CancellationToken ct = default);

    Task<Result<Unit>> DeleteBackupAsync(
        string vaultId,
        string filePath,
        CancellationToken ct = default);

    Task<Result<string>> ExportLedgerCsvAsync(
        string vaultId,
        string destinationCsvPath,
        CancellationToken ct = default);

    Task<Result<string>> ExportLedgerExcelAsync(
        string vaultId,
        string destinationXlsxPath,
        CancellationToken ct = default);

    Task<Result<string>> ExportLedgerPdfAsync(
        string vaultId,
        string destinationPdfPath,
        CancellationToken ct = default);
}
