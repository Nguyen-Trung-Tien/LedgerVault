using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Models;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LedgerVault.Tests.Integration;

public sealed class LedgerGuardsAndPlanningTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ServiceProvider _provider;
    private readonly IDatabaseBootstrapper _bootstrapper;
    private readonly IAccountService _accountService;
    private readonly ILedgerService _ledgerService;
    private readonly ICategoryService _categoryService;
    private readonly IDebtService _debtService;
    private readonly IBudgetService _budgetService;
    private readonly IAssetService _assetService;

    public LedgerGuardsAndPlanningTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"lv-p2-int-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        var services = new ServiceCollection();
        services.AddLedgerVaultInfrastructure(_tempDir);
        _provider = services.BuildServiceProvider();
        _bootstrapper = _provider.GetRequiredService<IDatabaseBootstrapper>();
        _accountService = _provider.GetRequiredService<IAccountService>();
        _ledgerService = _provider.GetRequiredService<ILedgerService>();
        _categoryService = _provider.GetRequiredService<ICategoryService>();
        _debtService = _provider.GetRequiredService<IDebtService>();
        _budgetService = _provider.GetRequiredService<IBudgetService>();
        _assetService = _provider.GetRequiredService<IAssetService>();
    }

    public void Dispose()
    {
        _provider.Dispose();
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* ignore cleanup lock */ }
    }

    [Fact]
    public async Task LedgerGuards_BlockArchivedAccountAndOpeningOrReversalMutations()
    {
        var vaultId = "guard-vault";
        var boot = await _bootstrapper.BootstrapAsync(vaultId);
        Assert.True(boot.IsSuccess);

        var cash = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Cash Wallet", AccountType.Asset, AccountSubType.Cash, "VND", true, 500_000));
        var expense = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Expense Offset", AccountType.Expense, AccountSubType.Cash, "VND", false, 0));
        var zeroWallet = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Zero Wallet", AccountType.Asset, AccountSubType.Cash, "VND", true, 0));

        Assert.True(cash.IsSuccess && expense.IsSuccess && zeroWallet.IsSuccess);

        // 1. Archive zero wallet and verify posting to it is blocked
        var arch = await _accountService.SetArchivedAsync(vaultId, zeroWallet.Value!.Account.Id, true, zeroWallet.Value.Account.Version);
        Assert.True(arch.IsSuccess);

        var archivedPost = await _ledgerService.PostJournalEntryAsync(new PostJournalEntryRequest(
            vaultId, "2026-03-10", "Should fail", EntryType.Standard,
            [
                new(expense.Value!.Account.Id, null, LineDirection.Debit, 50_000, "VND", 50_000, "1"),
                new(zeroWallet.Value.Account.Id, null, LineDirection.Credit, 50_000, "VND", 50_000, "1")
            ]));
        Assert.False(archivedPost.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerAccountArchived, archivedPost.Error?.Code);

        // 2. Verify OPENING entry cannot be voided or updated
        var entries = await _ledgerService.ListJournalEntriesAsync(vaultId, limit: 20);
        Assert.True(entries.IsSuccess);
        var openingEntry = entries.Value!.First(e => e.Entry.EntryType == EntryType.Opening).Entry;

        var voidOpening = await _ledgerService.VoidEntryAsync(vaultId, openingEntry.Id, openingEntry.Version);
        Assert.False(voidOpening.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerSystemEntryLocked, voidOpening.Error?.Code);

        // 3. Verify REVERSAL entry cannot be voided
        var stdPost = await _ledgerService.PostJournalEntryAsync(new PostJournalEntryRequest(
            vaultId, "2026-03-11", "Lunch", EntryType.Standard,
            [
                new(expense.Value.Account.Id, null, LineDirection.Debit, 100_000, "VND", 100_000, "1"),
                new(cash.Value!.Account.Id, null, LineDirection.Credit, 100_000, "VND", 100_000, "1")
            ]));
        Assert.True(stdPost.IsSuccess);

        var rev = await _ledgerService.ReverseEntryAsync(vaultId, stdPost.Value!.Id, "2026-03-12", stdPost.Value.Version);
        Assert.True(rev.IsSuccess);

        var voidRev = await _ledgerService.VoidEntryAsync(vaultId, rev.Value!.Id, rev.Value.Version);
        Assert.False(voidRev.IsSuccess);
        Assert.Equal(ErrorCodes.LedgerSystemEntryLocked, voidRev.Error?.Code);
    }

    [Fact]
    public async Task CategoryGuards_BlockCyclesAndParentKindMismatch()
    {
        var vaultId = "cat-vault";
        Assert.True((await _bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var parentExp = await _categoryService.CreateCategoryAsync(vaultId, "Food", CategoryKind.Expense);
        var childExp = await _categoryService.CreateCategoryAsync(vaultId, "Coffee", CategoryKind.Expense, parentId: parentExp.Value!.Id);
        var incCat = await _categoryService.CreateCategoryAsync(vaultId, "Salary", CategoryKind.Income);
        Assert.True(parentExp.IsSuccess && childExp.IsSuccess && incCat.IsSuccess);

        // Cycle A -> B -> A must be rejected
        var cycle = await _categoryService.UpdateCategoryAsync(vaultId, parentExp.Value.Id, "Food", CategoryKind.Expense, parentId: childExp.Value!.Id);
        Assert.False(cycle.IsSuccess);

        // Parent-child kind mismatch (Income under Expense) must be rejected
        var mismatch = await _categoryService.CreateCategoryAsync(vaultId, "Bad Child", CategoryKind.Income, parentId: parentExp.Value.Id);
        Assert.False(mismatch.IsSuccess);
    }

    [Fact]
    public async Task DebtDay31_BudgetParentChildRollup_AndCrypto8DecimalPrecision()
    {
        var vaultId = "planning-vault";
        Assert.True((await _bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        // 1. Debt statement_day=31 and due_day=31 (enabled by migration 0004)
        var card = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Visa 31", AccountType.Liability, AccountSubType.CreditCard, "VND", false, 0));
        Assert.True(card.IsSuccess);

        var debtUpsert = await _debtService.UpsertDebtProfileAsync(new UpsertDebtProfileRequest(
            vaultId, card.Value!.Account.Id, 50_000_000, StatementDay: 31, DueDay: 31, AnnualInterestRatePercent: 24m, MinimumPaymentMinor: 1_000_000));
        Assert.True(debtUpsert.IsSuccess);

        // Zero-balance card should report 0 minimum payment
        var debtOv = await _debtService.GetOverviewAsync(vaultId);
        Assert.True(debtOv.IsSuccess);
        Assert.Equal(0L, debtOv.Value!.TotalMinimumPaymentMinor);

        // 2. Budget parent-child rollup & future month dayOfMonth == 0
        var cash = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Cash", AccountType.Asset, AccountSubType.Cash, "VND", true, 10_000_000));
        var expAcc = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Exp", AccountType.Expense, AccountSubType.Cash, "VND", false, 0));
        var parentCat = await _categoryService.CreateCategoryAsync(vaultId, "Dining", CategoryKind.Expense);
        var childCat = await _categoryService.CreateCategoryAsync(vaultId, "Street Food", CategoryKind.Expense, parentId: parentCat.Value!.Id);

        Assert.True((await _budgetService.UpsertEnvelopeAsync(vaultId, "2026-03", parentCat.Value.Id, 2_000_000, false)).IsSuccess);
        Assert.True((await _ledgerService.PostJournalEntryAsync(new PostJournalEntryRequest(
            vaultId, "2026-03-05", "Pho", EntryType.Standard,
            [
                new(expAcc.Value!.Account.Id, childCat.Value!.Id, LineDirection.Debit, 350_000, "VND", 350_000, "1"),
                new(cash.Value!.Account.Id, null, LineDirection.Credit, 350_000, "VND", 350_000, "1")
            ]))).IsSuccess);

        var budgetMar = await _budgetService.GetMonthOverviewAsync(vaultId, "2026-03");
        Assert.True(budgetMar.IsSuccess);
        var diningEnv = budgetMar.Value!.Envelopes.Single(e => e.CategoryId == parentCat.Value.Id);
        Assert.Equal(350_000L, diningEnv.SpentMinor);

        var futureBudget = await _budgetService.GetMonthOverviewAsync(vaultId, "2099-06");
        Assert.True(futureBudget.IsSuccess);
        Assert.Equal(0, futureBudget.Value!.DayOfMonth);

        // 3. Crypto 8-decimal precision
        var btc = await _accountService.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Bitcoin", AccountType.Asset, AccountSubType.Investment, "VND", false, 0));
        var valRes = await _assetService.RecordValuationAsync(vaultId, btc.Value!.Account.Id, "2026-03-10", 0.00123456m, 2_000_000_000L);
        Assert.True(valRes.IsSuccess);
        Assert.Equal("0.00123456", valRes.Value!.QuantityText);
    }
}
