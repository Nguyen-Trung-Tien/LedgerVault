using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Integration;

public sealed class SavingsLifecycleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_savings_test_{Guid.NewGuid():N}");

    private (
        SettingsStore Settings,
        SqliteConnectionFactory Factory,
        DatabaseBootstrapper Bootstrapper,
        AccountService Accounts,
        AssetService Assets,
        FinancialHealthService Health) CreateFixture()
    {
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, new CorrelationContext(), factory,
            new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance),
            new SeedRunner(factory, NullLogger<SeedRunner>.Instance),
            auditLog, NullLogger<DatabaseBootstrapper>.Instance);
        var ledger = new LedgerService(factory, NullLogger<LedgerService>.Instance);
        var accounts = new AccountService(factory, ledger, NullLogger<AccountService>.Instance);
        var assets = new AssetService(factory, accounts, NullLogger<AssetService>.Instance);
        var health = new FinancialHealthService(factory, accounts, NullLogger<FinancialHealthService>.Instance);
        return (settings, factory, bootstrapper, accounts, assets, health);
    }

    [Fact]
    public async Task SavingsLifecycle_UpsertWithdrawRolloverAndEarlySettle_WorkAndRecordInterestIncomeOnly()
    {
        const string vaultId = "savings-life-test";
        var (settings, factory, bootstrapper, accounts, assets, health) = CreateFixture();
        using var _s = settings;
        using var _f = factory;

        Assert.True((await bootstrapper.BootstrapAsync(vaultId)).IsSuccess);

        var bank = (await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Main Bank", AccountType.Asset, AccountSubType.Bank, "VND", IsLiquid: true))).Value!;
        var savWithdraw = (await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Passbook 6M", AccountType.Asset, AccountSubType.Savings, "VND", IsLiquid: false, OpeningBalanceMinor: 100_000_000))).Value!;

        // 1. Upsert savings profile: 100M VND, 6%/yr, 6 months (2026-06-01 -> 2026-12-01 = 183 days)
        Assert.True((await assets.UpsertSavingsProfileAsync(new UpsertSavingsProfileRequest(
            vaultId, savWithdraw.Account.Id, 100_000_000, 6m, 0.1m, 6, "2026-06-01", SavingsRolloverMode.None))).IsSuccess);

        var portfolio = await assets.GetPortfolioAsync(vaultId);
        Assert.True(portfolio.IsSuccess);
        var expected183 = assets.CalculateSavingsMaturityInterest(100_000_000, 6m, 183);
        Assert.Equal(expected183, portfolio.Value!.TotalExpectedSavingsInterestMinor);

        var savHolding = portfolio.Value.Holdings.Single(h => h.AccountId == savWithdraw.Account.Id);
        Assert.NotNull(savHolding.SavingsProfile);
        Assert.Equal("2026-12-01", savHolding.SavingsProfile!.MaturityDate);

        // 2. Mature & Withdraw to Main Bank: Principal = Transfer (not Income), Interest = Income!
        var settleDate = DateTime.UtcNow.ToString("yyyy-MM-dd");
        Assert.True((await assets.SettleSavingsAsync(new SettleSavingsRequest(
            vaultId, savWithdraw.Account.Id, settleDate, SavingsSettlementMode.Withdraw, expected183, bank.Account.Id, "Maturity payout"))).IsSuccess);

        var accAfterWithdraw = (await accounts.ListAccountsAsync(vaultId)).Value!;
        Assert.Equal(0L, accAfterWithdraw.Single(a => a.Account.Id == savWithdraw.Account.Id).CurrentBalanceMinor);
        Assert.Equal(100_000_000L + expected183, accAfterWithdraw.Single(a => a.Account.Id == bank.Account.Id).CurrentBalanceMinor);

        // Verify FinancialHealth monthly income counts ONLY the interest, NOT the 100M principal!
        var healthSnap = await health.GetSnapshotAsync(vaultId);
        Assert.True(healthSnap.IsSuccess);
        Assert.Equal(expected183, healthSnap.Value!.MonthlyIncomeMinor);

        // 3. Rollover Principal + Interest compounds balance and advances maturity date
        var savRoll = (await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Rollover Book", AccountType.Asset, AccountSubType.Savings, "VND", IsLiquid: false, OpeningBalanceMinor: 50_000_000))).Value!;
        Assert.True((await assets.UpsertSavingsProfileAsync(new UpsertSavingsProfileRequest(
            vaultId, savRoll.Account.Id, 50_000_000, 6m, 0.2m, 6, "2026-06-01", SavingsRolloverMode.PrincipalAndInterest))).IsSuccess);

        Assert.True((await assets.SettleSavingsAsync(new SettleSavingsRequest(
            vaultId, savRoll.Account.Id, settleDate, SavingsSettlementMode.RolloverPrincipalAndInterest, 1_500_000))).IsSuccess);

        var portfolioAfterRoll = (await assets.GetPortfolioAsync(vaultId)).Value!;
        var rollHolding = portfolioAfterRoll.Holdings.Single(h => h.AccountId == savRoll.Account.Id);
        Assert.Equal(51_500_000L, rollHolding.BookValueMinor);
        Assert.Equal(51_500_000L, rollHolding.SavingsProfile!.PrincipalMinor);
        Assert.Equal("ACTIVE", rollHolding.SavingsProfile.Status);
        Assert.Equal(settleDate, rollHolding.SavingsProfile.StartDate);

        // 4. Early settlement marks SETTLED and pays lower actual interest to payout bank
        var savEarly = (await accounts.CreateAccountAsync(new CreateAccountRequest(
            vaultId, "Early Book", AccountType.Asset, AccountSubType.Savings, "VND", IsLiquid: false, OpeningBalanceMinor: 20_000_000))).Value!;
        Assert.True((await assets.UpsertSavingsProfileAsync(new UpsertSavingsProfileRequest(
            vaultId, savEarly.Account.Id, 20_000_000, 6m, 0.1m, 12, "2026-11-01", SavingsRolloverMode.None))).IsSuccess);

        Assert.True((await assets.SettleSavingsAsync(new SettleSavingsRequest(
            vaultId, savEarly.Account.Id, settleDate, SavingsSettlementMode.EarlySettle, 15_000, bank.Account.Id))).IsSuccess);

        var earlyAfter = (await assets.GetPortfolioAsync(vaultId)).Value!.Holdings.Single(h => h.AccountId == savEarly.Account.Id);
        Assert.Equal("SETTLED", earlyAfter.SavingsProfile!.Status);
        Assert.Equal(0L, earlyAfter.BookValueMinor);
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
            // Best-effort temp cleanup.
        }
    }
}
