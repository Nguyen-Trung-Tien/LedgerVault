using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Import;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class Slices4To10Tests
{
    [Fact]
    public void AutoRule_ReDoS_Enforces100msTimeout()
    {
        var evilRule = new AutoRule(
            "r1", "Evil", 1, MatchField.Description, MatchOperator.Regex,
            "(a+)+$", "cat1", null, true);

        var evilInput = new string('a', 35) + "!";
        var res = StatementImportService.EvaluateRule(evilRule, evilInput, 1000);

        Assert.False(res.IsSuccess);
        Assert.Equal(ErrorCodes.ImportRegexTimeout, res.Error?.Code);
    }

    [Fact]
    public void AutoRule_ContainsAndRange_MatchAccurately()
    {
        var containsRule = new AutoRule("r1", "Coffee", 1, MatchField.Description, MatchOperator.Contains, "HIGHLANDS", "cat_food", null, true);
        Assert.True(StatementImportService.EvaluateRule(containsRule, "POS HIGHLANDS COFFEE HCMC", 55_000).Value);

        var rangeRule = new AutoRule("r2", "Mid", 2, MatchField.Amount, MatchOperator.Range, "50000-100000", "cat_food", null, true);
        Assert.True(StatementImportService.EvaluateRule(rangeRule, "Lunch", 75_000).Value);
        Assert.False(StatementImportService.EvaluateRule(rangeRule, "Lunch", 120_000).Value);
    }

    [Fact]
    public void DebtPayoff_AvalancheSavesInterestComparedToSnowball()
    {
        var debts = new List<DebtItemOverview>
        {
            new("a1", "Small Low APR", AccountSubType.Loan, "VND", 5_000_000, 0, 0, 15, 25, "2026-01-15", "2026-01-25", 6m, 500_000, 12, 0),
            new("a2", "Big High APR Card", AccountSubType.CreditCard, "VND", 20_000_000, 30_000_000, 10_000_000, 20, 5, "2026-01-20", "2026-02-05", 28m, 1_000_000, 0, 0)
        };

        var cmp = DebtService.SimulatePayoffComparison(debts, extraMonthlyMinor: 2_000_000);

        Assert.True(cmp.Avalanche.TotalInterestMinor <= cmp.Snowball.TotalInterestMinor);
        Assert.True(cmp.InterestSavedByAvalancheMinor >= 0);
        Assert.True(cmp.Avalanche.MonthsToPayoff > 0);
    }

    [Fact]
    public void DebtService_ShortMonthClamping_Feb28HandledSafely()
    {
        var nextDate = DebtService.ResolveNextMonthlyDate(new DateOnly(2026, 2, 1), 31);
        Assert.Equal("2026-02-28", nextDate);
    }

    [Fact]
    public void RecurringService_MonthlyClamp_Jan31ToFeb28()
    {
        var rule = new RecurringRule("rec1", "Rent", RecurringFrequency.Monthly, 1, 31, "2026-01-31", 3, "{}", true, 1);
        var next = RecurringService.ComputeNextDueDate(rule);
        Assert.Equal("2026-02-28", next);
    }

    [Fact]
    public void AssetService_SavingsMaturityInterest_UsesExactDecimal()
    {
        var svc = new AssetService(null!, null!, NullLogger<AssetService>.Instance);
        // 100,000,000 VND @ 6% for 365 days = 6,000,000 VND exactly
        var interest = svc.CalculateSavingsMaturityInterest(100_000_000, 6m, 365);
        Assert.Equal(6_000_000, interest);
    }
}
