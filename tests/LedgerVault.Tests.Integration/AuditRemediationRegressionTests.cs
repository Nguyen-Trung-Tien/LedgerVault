using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure.Concurrency;
using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Import;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Integration;

public sealed class AuditRemediationRegressionTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_int_reg_{Guid.NewGuid():N}");

    [Fact]
    public async Task StatementImport_PreservesSignedInflowAndOutflow_AndPopulatesImportBatches()
    {
        const string vaultId = "import-sign-test";
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        using var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        using var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, new CorrelationContext(), factory,
            new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance),
            new SeedRunner(factory, NullLogger<SeedRunner>.Instance),
            auditLog, NullLogger<DatabaseBootstrapper>.Instance);
        var ledger = new LedgerService(factory, NullLogger<LedgerService>.Instance);
        var accounts = new AccountService(factory, ledger, NullLogger<AccountService>.Instance);
        var guard = new FileSystemGuard(new SafePathValidator(), NullLogger<FileSystemGuard>.Instance);
        using var runner = new BackgroundTaskRunner(NullLogger<BackgroundTaskRunner>.Instance);
        var importSvc = new StatementImportService(factory, ledger, auditLog, runner, NullLogger<StatementImportService>.Instance, guard);

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var bankRes = await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Main Bank", AccountType.Asset, AccountSubType.Bank, "VND"));
        var offsetRes = await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "General Clearing", AccountType.Expense, AccountSubType.Cash, "VND"));
        Assert.True(bankRes.IsSuccess && offsetRes.IsSuccess);

        var csvPath = Path.Combine(_tempRoot, "statement.csv");
        await File.WriteAllTextAsync(csvPath, """
            Date,Description,Amount
            2026-12-01,Salary Deposit,+10000000
            2026-12-02,Grocery Store,-2500000
            """);

        var preview = await importSvc.PreviewCsvAsync(vaultId, csvPath, new CsvColumnMapping());
        Assert.True(preview.IsSuccess);
        Assert.Equal(2, preview.Value!.ValidRows);
        Assert.True(preview.Value.Rows[0].IsInflow);
        Assert.False(preview.Value.Rows[1].IsInflow);

        var commit = await importSvc.CommitImportAsync(vaultId, bankRes.Value!.Account.Id, offsetRes.Value!.Account.Id, preview.Value);
        Assert.True(commit.IsSuccess);
        Assert.Equal(2, commit.Value!.ImportedRows);

        // Bank balance must be +10,000,000 - 2,500,000 = +7,500,000 VND
        var listRes = await accounts.ListAccountsAsync(vaultId);
        Assert.True(listRes.IsSuccess);
        Assert.Equal(7_500_000L, listRes.Value!.Single(a => a.Account.Id == bankRes.Value.Account.Id).CurrentBalanceMinor);

        // Verify import_batches row was populated
        var connRes = await factory.OpenVaultConnectionAsync(vaultId);
        await using var conn = connRes.Value!;
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT imported_rows FROM import_batches WHERE id = @id;";
        cmd.Parameters.AddWithValue("@id", commit.Value.BatchId);
        Assert.Equal(2L, Convert.ToInt64(await cmd.ExecuteScalarAsync()));

        // Verify SafePathValidator blocks ADS / disallowed extension
        var badExt = await importSvc.PreviewCsvAsync(vaultId, Path.Combine(_tempRoot, "malicious.exe"), new CsvColumnMapping());
        Assert.False(badExt.IsSuccess);
        Assert.Equal(ErrorCodes.IoPathTraversal, badExt.Error?.Code);
    }

    [Fact]
    public async Task CategoryService_DeleteReferencedByAutoRule_ReturnsCleanValidationError()
    {
        const string vaultId = "cat-fk-test";
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        using var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        using var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, new CorrelationContext(), factory,
            new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance),
            new SeedRunner(factory, NullLogger<SeedRunner>.Instance),
            auditLog, NullLogger<DatabaseBootstrapper>.Instance);
        var categories = new CategoryService(factory, NullLogger<CategoryService>.Instance);
        using var runner = new BackgroundTaskRunner(NullLogger<BackgroundTaskRunner>.Instance);
        var importSvc = new StatementImportService(factory, new LedgerService(factory, NullLogger<LedgerService>.Instance), auditLog, runner, NullLogger<StatementImportService>.Instance);

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var cat = await categories.CreateCategoryAsync(vaultId, "Coffee Shops", CategoryKind.Expense);
        Assert.True(cat.IsSuccess);

        var rule = await importSvc.SaveAutoRuleAsync(new SaveAutoRuleRequest(
            vaultId, null, "Highlands Rule", 1, MatchField.Description, MatchOperator.Contains, "HIGHLANDS", cat.Value!.Id));
        Assert.True(rule.IsSuccess);

        var del = await categories.DeleteCategoryAsync(vaultId, cat.Value.Id);
        Assert.False(del.IsSuccess);
        Assert.Equal("Categories.Error.InUse", del.Error?.I18nKey);
    }

    [Fact]
    public async Task PhaseB_SplitLineUpdate_Unreconcile_Pagination_MultiScenario_AndCategoryHierarchy()
    {
        const string vaultId = "phase-b-test";
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        using var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        using var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, new CorrelationContext(), factory,
            new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance),
            new SeedRunner(factory, NullLogger<SeedRunner>.Instance),
            auditLog, NullLogger<DatabaseBootstrapper>.Instance);
        var ledger = new LedgerService(factory, NullLogger<LedgerService>.Instance);
        var accounts = new AccountService(factory, ledger, NullLogger<AccountService>.Instance);
        var categories = new CategoryService(factory, NullLogger<CategoryService>.Instance);
        var health = new FinancialHealthService(factory, accounts, NullLogger<FinancialHealthService>.Instance);
        var recurring = new RecurringService(factory, ledger, NullLogger<RecurringService>.Instance);
        var forecast = new ForecastService(factory, health, recurring, NullLogger<ForecastService>.Instance);

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        // 1. Category parent/child hierarchy + delete parent blocked
        var parentCat = await categories.CreateCategoryAsync(vaultId, "Transport", CategoryKind.Expense);
        Assert.True(parentCat.IsSuccess);
        var childCat = await categories.CreateCategoryAsync(vaultId, "Fuel", CategoryKind.Expense, parentId: parentCat.Value!.Id);
        Assert.True(childCat.IsSuccess);
        Assert.Equal(parentCat.Value.Id, childCat.Value!.ParentId);
        var delParent = await categories.DeleteCategoryAsync(vaultId, parentCat.Value.Id);
        Assert.False(delParent.IsSuccess);

        // 2. Ledger Split update + Unreconcile + offset pagination
        var cash = await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "Cash", AccountType.Asset, AccountSubType.Cash));
        var exp = await accounts.CreateAccountAsync(new CreateAccountRequest(vaultId, "General Expense", AccountType.Expense, AccountSubType.Cash));
        Assert.True(cash.IsSuccess && exp.IsSuccess);

        var post = await ledger.PostJournalEntryAsync(new Application.Validation.PostJournalEntryRequest(
            vaultId, "2026-12-10", "Initial", EntryType.Standard,
            [
                new Application.Validation.JournalLineInput(exp.Value!.Account.Id, parentCat.Value.Id, LineDirection.Debit, 200_000, "VND", 200_000, "1"),
                new Application.Validation.JournalLineInput(cash.Value!.Account.Id, null, LineDirection.Credit, 200_000, "VND", 200_000, "1")
            ]));
        Assert.True(post.IsSuccess);

        var rec = await ledger.ReconcileEntryAsync(vaultId, post.Value!.Id, post.Value.Version);
        Assert.True(rec.IsSuccess);
        var unrec = await ledger.UnreconcileEntryAsync(vaultId, rec.Value!.Id, rec.Value.Version);
        Assert.True(unrec.IsSuccess);
        Assert.Equal(EntryStatus.Posted, unrec.Value!.Status);

        var splitUpdate = await ledger.UpdateJournalEntryAsync(new Application.Validation.UpdateJournalEntryRequest(
            vaultId, unrec.Value.Id, unrec.Value.Version, "2026-12-10", "Split Expense",
            Lines:
            [
                new Application.Validation.JournalLineInput(exp.Value.Account.Id, parentCat.Value.Id, LineDirection.Debit, 120_000, "VND", 120_000, "1"),
                new Application.Validation.JournalLineInput(exp.Value.Account.Id, childCat.Value.Id, LineDirection.Debit, 80_000, "VND", 80_000, "1"),
                new Application.Validation.JournalLineInput(cash.Value.Account.Id, null, LineDirection.Credit, 200_000, "VND", 200_000, "1")
            ]));
        Assert.True(splitUpdate.IsSuccess);
        Assert.Equal(EntryType.Split, splitUpdate.Value!.EntryType);
        var updatedLines = await ledger.GetEntryLinesAsync(vaultId, splitUpdate.Value.Id);
        Assert.Equal(3, updatedLines.Value!.Count);

        var pageOffset = await ledger.ListJournalEntriesAsync(vaultId, limit: 1, offset: 1);
        Assert.True(pageOffset.IsSuccess);

        // 3. Multi-scenario Forecast CRUD
        var newScn = await forecast.CreateScenarioAsync(vaultId, "Buy Car 2027", horizonMonths: 12, safetyBufferMinor: 20_000_000);
        Assert.True(newScn.IsSuccess);
        var scnList = await forecast.ListScenariosAsync(vaultId);
        Assert.True(scnList.IsSuccess);
        Assert.True(scnList.Value!.Count >= 2);

        var addItem = await forecast.AddScenarioItemAsync(vaultId, "Car Installment", ScenarioItemKind.Installment, 5_000_000, "2026-12", 6, scenarioId: newScn.Value!.Id);
        Assert.True(addItem.IsSuccess);
        var simRes = await forecast.SimulateAsync(vaultId, 12, 20_000_000, scenarioId: newScn.Value.Id);
        Assert.True(simRes.IsSuccess);
        Assert.Equal("Buy Car 2027", simRes.Value!.ScenarioName);
        Assert.Single(simRes.Value.Items);

        var delScn = await forecast.DeleteScenarioAsync(vaultId, newScn.Value.Id);
        Assert.True(delScn.IsSuccess);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore transient cleanup lock.
        }
    }
}
