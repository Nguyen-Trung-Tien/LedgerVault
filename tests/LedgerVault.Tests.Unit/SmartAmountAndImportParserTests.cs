using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Import;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class SmartAmountAndImportParserTests
{
    [Theory]
    [InlineData("10,50", "USD", 1050)]
    [InlineData("10,5", "USD", 1050)]
    [InlineData("1.250,50", "USD", 125050)]
    [InlineData("1,250.50", "USD", 125050)]
    [InlineData("1.500.000", "VND", 1_500_000)]
    [InlineData("50k x 2", "VND", 100_000)]
    [InlineData("25k X 4", "VND", 100_000)]
    public void SmartAmountParser_ParsesLocalizedAndMultiplierExpressions(string raw, string currency, long expectedMinor)
    {
        var ok = SmartAmountParser.TryEvaluateMinor(raw, currency, out var actual, out _);
        Assert.True(ok);
        Assert.Equal(expectedMinor, actual);
    }

    [Theory]
    [InlineData("1.5", "VND")]
    [InlineData("10,5", "VND")]
    [InlineData("99.99", "VND")]
    public void SmartAmountParser_RejectsAmbiguousFractionalVnd(string raw, string currency)
    {
        var ok = SmartAmountParser.TryEvaluateMinor(raw, currency, out _, out _);
        Assert.False(ok);
    }

    [Theory]
    [InlineData("(500,000)", ".", -500_000)]
    [InlineData("1.250.000 VND", ",", 1_250_000)]
    [InlineData("-250,000 đ", ".", -250_000)]
    [InlineData("($42.50)", ".", -42.50)]
    public void StatementImport_ParsesParenthesesNegativesAndCurrencySuffixes(string raw, string decimalSep, decimal expected)
    {
        var ok = StatementImportService.TryParseLocalizedAmount(raw, decimalSep, out var actual);
        Assert.True(ok);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void StatementImport_ParseCsvDocument_PreservesMultilineQuotedFields()
    {
        var csv = "Date,Description,Amount\r\n" +
                  "01/03/2026,\"Chuyen khoan\nNoi dung dong 2\",-150000\r\n" +
                  "02/03/2026,\"Ca phe \"\"sua\"\"\",-45000\r\n";

        var rows = StatementImportService.ParseCsvDocument(csv, ',');
        Assert.Equal(3, rows.Count);
        Assert.Equal("Chuyen khoan\nNoi dung dong 2", rows[1][1]);
        Assert.Equal("Ca phe \"sua\"", rows[2][1]);
    }

    [Fact]
    public void DebtPayoff_FlagsUnpayableWhenMinimumBelowMonthlyInterest()
    {
        var debts = new List<DebtItemOverview>
        {
            new(
                AccountId: "cc_1",
                AccountName: "High APR Card",
                SubType: AccountSubType.CreditCard,
                Currency: "VND",
                CurrentBalanceMinor: 100_000_000,
                CreditLimitMinor: 150_000_000,
                AvailableCreditMinor: 50_000_000,
                StatementDay: 31,
                DueDay: 15,
                NextStatementDate: "2026-02-28",
                NextDueDate: "2026-03-15",
                AnnualInterestRatePercent: 36m, // 3% / month = 3,000,000 interest/month
                MinimumPaymentMinor: 500_000,   // Far below monthly interest
                TotalInstallments: 0,
                PaidInstallments: 0)
        };

        var comparison = DebtService.SimulatePayoffComparison(debts, extraMonthlyMinor: 0);
        Assert.True(comparison.Snowball.IsUnpayable);
        Assert.True(comparison.Avalanche.IsUnpayable);
    }

    [Fact]
    public void DebtService_ResolveNextMonthlyDate_ClampsDay31InFebruary()
    {
        var resolved = DebtService.ResolveNextMonthlyDate(new DateOnly(2026, 2, 1), 31);
        Assert.Equal("2026-02-28", resolved);
    }
}
