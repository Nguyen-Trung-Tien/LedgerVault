using System.Reflection;
using System.Xml.Linq;
using LedgerVault.Application.Common;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Enums;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class ErrorCatalogAndGuardsTests
{
    [Fact]
    public void ErrorCatalog_MapsEveryErrorCode_ToMatchingI18nKey_InBothReswFiles()
    {
        var allCodes = typeof(ErrorCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        Assert.NotEmpty(allCodes);

        var viKeys = LoadReswKeys(Path.Combine(FindRepoRoot(), "Strings", "vi", "Resources.resw"));
        var enKeys = LoadReswKeys(Path.Combine(FindRepoRoot(), "Strings", "en", "Resources.resw"));

        foreach (var code in allCodes)
        {
            Assert.True(ErrorCatalog.IsKnownCode(code), $"Code missing in ErrorCatalog: {code}");
            var error = ErrorCatalog.Create(code);
            Assert.Equal(code, error.Code);
            Assert.Contains(error.I18nKey, viKeys);
            Assert.Contains(error.I18nKey, enKeys);
        }
    }

    [Fact]
    public void ErrorCatalog_UnknownCode_FallsBackToInternalUnexpected()
    {
        var err = ErrorCatalog.Create("NON_EXISTENT_CODE");
        Assert.Equal(ErrorCodes.InternalUnexpected, err.Code);
        Assert.Equal(ErrorI18nKeys.InternalUnexpected, err.I18nKey);
        Assert.Equal("NON_EXISTENT_CODE", err.Details?["unknownCode"]);
    }

    [Fact]
    public void Guards_ValidatePostJournalEntry_AcceptsBalanced_AndRejectsInvalid()
    {
        var balanced = new PostJournalEntryRequest(
            VaultId: "v1",
            EntryDate: "2026-12-22",
            Description: "Transfer savings",
            EntryType: EntryType.Transfer,
            Lines:
            [
                new JournalLineInput("acc1", null, LineDirection.Debit, 500_000, "VND", 500_000, "1"),
                new JournalLineInput("acc2", null, LineDirection.Credit, 500_000, "VND", 500_000, "1")
            ]);
        Assert.Null(Guards.ValidatePostJournalEntry(balanced));

        var unbalanced = balanced with
        {
            Lines =
            [
                new JournalLineInput("acc1", null, LineDirection.Debit, 500_000, "VND", 500_000, "1"),
                new JournalLineInput("acc2", null, LineDirection.Credit, 400_000, "VND", 400_000, "1")
            ]
        };
        Assert.Equal(ErrorCodes.LedgerUnbalanced, Guards.ValidatePostJournalEntry(unbalanced)?.Code);

        var badDate = balanced with { EntryDate = "22/12/2026" };
        Assert.Equal(ErrorCodes.ValidationInvalidDate, Guards.ValidatePostJournalEntry(badDate)?.Code);

        var negativeAmount = balanced with
        {
            Lines =
            [
                new JournalLineInput("acc1", null, LineDirection.Debit, -100, "VND", -100, "1"),
                new JournalLineInput("acc2", null, LineDirection.Credit, -100, "VND", -100, "1")
            ]
        };
        Assert.Equal(ErrorCodes.ValidationInvalidAmount, Guards.ValidatePostJournalEntry(negativeAmount)?.Code);

        var currencyMismatch = balanced with
        {
            Lines =
            [
                new JournalLineInput("acc1", null, LineDirection.Debit, 100, "USD", 100, "1"),
                new JournalLineInput("acc2", null, LineDirection.Credit, 100, "VND", 100, "1")
            ]
        };
        Assert.Equal(ErrorCodes.ValidationCurrencyMismatch, Guards.ValidatePostJournalEntry(currencyMismatch)?.Code);
    }

    [Fact]
    public void Guards_BackupPassword_And_Pin_ValidatePolicy()
    {
        Assert.NotNull(Guards.BackupPassword("short"));
        Assert.Equal(ErrorCodes.ValidationRequired, Guards.BackupPassword("123456789")?.Code);
        Assert.Null(Guards.BackupPassword("StrongBackupPwd!2026"));

        Assert.Equal(ErrorCodes.CryptoInvalidPin, Guards.Pin("12345")?.Code);
        Assert.Equal(ErrorCodes.CryptoInvalidPin, Guards.Pin("12ab56")?.Code);
        Assert.Null(Guards.Pin("482910"));
    }

    private static HashSet<string> LoadReswKeys(string path)
    {
        var doc = XDocument.Load(path);
        return doc.Descendants("data")
            .Select(d => d.Attribute("name")?.Value ?? string.Empty)
            .Where(n => n.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LedgerVault.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not find LedgerVault.sln");
    }
}
