using System.Globalization;
using System.Text.RegularExpressions;
using LedgerVault.Application.Common;
using LedgerVault.Domain.Enums;

namespace LedgerVault.Application.Validation;

public sealed record JournalLineInput(
    string AccountId,
    string? CategoryId,
    LineDirection Direction,
    long AmountMinor,
    string Currency,
    long BaseAmountMinor,
    string ExchangeRateSnapshot,
    string? Memo = null);

public sealed record PostJournalEntryRequest(
    string VaultId,
    string EntryDate,
    string Description,
    EntryType EntryType,
    IReadOnlyList<JournalLineInput> Lines,
    string? Notes = null,
    string? ImportHash = null,
    string? ImportBatchId = null,
    string? RecurringRuleId = null);

public sealed record UpdateJournalEntryRequest(
    string VaultId,
    string EntryId,
    int ExpectedVersion,
    string EntryDate,
    string Description,
    string? Notes = null,
    IReadOnlyList<JournalLineInput>? Lines = null);

/// <summary>
/// Typed input guards returning structured AppError codes (zero hard-coded UI text).
/// </summary>
public static partial class Guards
{
    public const int MinBackupPasswordLength = 10;
    public const int PinLength = 6;

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex IsoDateRegex();

    [GeneratedRegex(@"^\d{6}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex PinRegex();

    public static AppError? Required(string? value, string fieldName) =>
        string.IsNullOrWhiteSpace(value)
            ? ErrorCatalog.Create(
                ErrorCodes.ValidationRequired,
                new Dictionary<string, string> { ["field"] = fieldName })
            : null;

    public static AppError? PositiveAmount(long amountMinor, string fieldName) =>
        amountMinor <= 0
            ? ErrorCatalog.Create(
                ErrorCodes.ValidationInvalidAmount,
                new Dictionary<string, string> { ["field"] = fieldName })
            : null;

    public static AppError? NonNegativeVersion(int version, string fieldName) =>
        version < 1
            ? ErrorCatalog.Create(
                ErrorCodes.ValidationRequired,
                new Dictionary<string, string> { ["field"] = fieldName })
            : null;

    public static AppError? IsoDate(string? dateText, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(dateText) || !IsoDateRegex().IsMatch(dateText))
        {
            return ErrorCatalog.Create(
                ErrorCodes.ValidationInvalidDate,
                new Dictionary<string, string> { ["field"] = fieldName });
        }

        if (!DateOnly.TryParseExact(
                dateText,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _))
        {
            return ErrorCatalog.Create(
                ErrorCodes.ValidationInvalidDate,
                new Dictionary<string, string> { ["field"] = fieldName });
        }

        return null;
    }

    public static AppError? BackupPassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinBackupPasswordLength)
        {
            return ErrorCatalog.Create(
                ErrorCodes.ValidationRequired,
                new Dictionary<string, string>
                {
                    ["field"] = "backupPassword",
                    ["minLength"] = MinBackupPasswordLength.ToString(CultureInfo.InvariantCulture)
                });
        }

        return null;
    }

    public static AppError? Pin(string? pin)
    {
        if (string.IsNullOrWhiteSpace(pin) || !PinRegex().IsMatch(pin))
        {
            return ErrorCatalog.Create(
                ErrorCodes.CryptoInvalidPin,
                new Dictionary<string, string> { ["field"] = "pin" });
        }

        return null;
    }

    public static AppError? ValidatePostJournalEntry(PostJournalEntryRequest request)
    {
        if (Required(request.VaultId, "vaultId") is { } vaultErr)
        {
            return vaultErr;
        }

        if (IsoDate(request.EntryDate, "entryDate") is { } dateErr)
        {
            return dateErr;
        }

        if (Required(request.Description, "description") is { } descErr)
        {
            return descErr;
        }

        if (request.Lines is null || request.Lines.Count < 2)
        {
            return ErrorCatalog.Create(
                ErrorCodes.LedgerUnbalanced,
                new Dictionary<string, string> { ["reason"] = "minLines" });
        }

        long debitSum = 0;
        long creditSum = 0;
        var hasForeignFxLine = false;

        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            if (Required(line.AccountId, $"lines[{i}].accountId") is { } accErr)
            {
                return accErr;
            }

            if (Required(line.Currency, $"lines[{i}].currency") is { } curErr)
            {
                return curErr;
            }

            if (line.AmountMinor <= 0 || line.BaseAmountMinor <= 0)
            {
                return ErrorCatalog.Create(
                    ErrorCodes.ValidationInvalidAmount,
                    new Dictionary<string, string> { ["field"] = $"lines[{i}].amountMinor" });
            }

            if (!decimal.TryParse(
                    line.ExchangeRateSnapshot,
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out var rate) || rate <= 0m)
            {
                return ErrorCatalog.Create(
                    ErrorCodes.ValidationCurrencyMismatch,
                    new Dictionary<string, string> { ["field"] = $"lines[{i}].exchangeRateSnapshot" });
            }

            if (rate != 1m)
            {
                hasForeignFxLine = true;
            }

            try
            {
                checked
                {
                    if (line.Direction == LineDirection.Debit)
                    {
                        debitSum += line.BaseAmountMinor;
                    }
                    else
                    {
                        creditSum += line.BaseAmountMinor;
                    }
                }
            }
            catch (OverflowException)
            {
                return ErrorCatalog.Create(
                    ErrorCodes.ValidationInvalidAmount,
                    new Dictionary<string, string> { ["reason"] = "overflow" });
            }
        }

        var distinctCurrencies = request.Lines
            .Select(l => l.Currency.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctCurrencies.Count > 1 && !hasForeignFxLine)
        {
            return ErrorCatalog.Create(
                ErrorCodes.ValidationCurrencyMismatch,
                new Dictionary<string, string>
                {
                    ["expectedCurrency"] = distinctCurrencies[0],
                    ["actualCurrency"] = distinctCurrencies[1]
                });
        }

        if (debitSum != creditSum)
        {
            return ErrorCatalog.Create(
                ErrorCodes.LedgerUnbalanced,
                new Dictionary<string, string>
                {
                    ["debitSum"] = debitSum.ToString(CultureInfo.InvariantCulture),
                    ["creditSum"] = creditSum.ToString(CultureInfo.InvariantCulture)
                });
        }

        return null;
    }

    public static AppError? ValidateUpdateJournalEntry(UpdateJournalEntryRequest request) =>
        Required(request.VaultId, "vaultId")
        ?? Required(request.EntryId, "entryId")
        ?? NonNegativeVersion(request.ExpectedVersion, "expectedVersion")
        ?? IsoDate(request.EntryDate, "entryDate")
        ?? Required(request.Description, "description");
}
