using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using LedgerVault.Infrastructure.Database;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Import;

public sealed class StatementImportService(
    ISqliteConnectionFactory connectionFactory,
    ILedgerService ledgerService,
    IAuditLogService auditLogService,
    IBackgroundTaskRunner taskRunner,
    ILogger<StatementImportService> logger) : IStatementImportService
{
    private static readonly TimeSpan RegexHardTimeout = TimeSpan.FromMilliseconds(100);

    static StatementImportService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public async Task<Result<ImportPreviewResult>> PreviewCsvAsync(
        string vaultId,
        string filePath,
        CsvColumnMapping mapping,
        string currency = "VND",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return Result<ImportPreviewResult>.Fail(ErrorCodes.IoFileNotFound, ErrorI18nKeys.IoFileNotFound);
        }

        List<IReadOnlyList<string>> rawTable;
        string fileSha256;
        try
        {
            var bytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
            fileSha256 = Convert.ToHexString(SHA256.HashData(bytes));
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".xlsx")
            {
                rawTable = ReadXlsxRows(bytes);
            }
            else
            {
                var encoding = ResolveEncoding(bytes, mapping.EncodingName);
                var text = encoding.GetString(bytes);
                if (text.Length > 0 && text[0] == '\uFEFF')
                {
                    text = text[1..];
                }

                var delimiter = string.IsNullOrEmpty(mapping.Delimiter) ? ',' : mapping.Delimiter[0];
                var lines = text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
                rawTable = new List<IReadOnlyList<string>>(lines.Length);
                foreach (var line in lines)
                {
                    rawTable.Add(SplitCsvLine(line, delimiter));
                }
            }
        }
        catch (IOException ex)
        {
            logger.LogWarning(ex, "Import file appears locked: {FileName}.", Path.GetFileName(filePath));
            return Result<ImportPreviewResult>.Fail(ErrorCodes.IoFileLocked, ErrorI18nKeys.IoFileLocked, isRetryable: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or NotSupportedException)
        {
            logger.LogWarning(ex, "Invalid import file schema: {FileName}.", Path.GetFileName(filePath));
            return Result<ImportPreviewResult>.Fail(ErrorCodes.ImportSchemaInvalid, ErrorI18nKeys.ImportSchemaInvalid);
        }

        if (rawTable.Count <= mapping.SkipHeaderRows)
        {
            return Result<ImportPreviewResult>.Fail(ErrorCodes.ImportEmptyFile, ErrorI18nKeys.ImportEmptyFile);
        }

        var rulesRes = await ListAutoRulesAsync(vaultId, ct).ConfigureAwait(false);
        var activeRules = rulesRes.IsSuccess && rulesRes.Value is not null
            ? rulesRes.Value.Where(r => r.IsEnabled).OrderBy(r => r.Priority).ToList()
            : [];

        var existingHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var categoryNames = new Dictionary<string, string>(StringComparer.Ordinal);

        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<ImportPreviewResult>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using (var conn = connRes.Value)
        {
            await using (var hCmd = conn.CreateCommand())
            {
                hCmd.CommandText = "SELECT import_hash FROM journal_entries WHERE import_hash IS NOT NULL;";
                await using var r = await hCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    existingHashes.Add(r.GetString(0));
                }
            }

            await using (var cCmd = conn.CreateCommand())
            {
                cCmd.CommandText = "SELECT id, name FROM categories;";
                await using var r = await cCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    categoryNames[r.GetString(0)] = r.GetString(1);
                }
            }
        }

        var rows = new List<ImportPreviewRow>();
        var seenInBatch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validCount = 0;
        var dupCount = 0;
        var errCount = 0;

        for (var i = mapping.SkipHeaderRows; i < rawTable.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var cols = rawTable[i];
            var maxIdx = Math.Max(mapping.DateColumnIndex, Math.Max(mapping.DescriptionColumnIndex, mapping.AmountColumnIndex));
            if (cols.Count <= maxIdx)
            {
                errCount++;
                rows.Add(new ImportPreviewRow(i + 1, string.Empty, string.Join(" | ", cols), 0, currency, string.Empty, false, null, null, "Column index out of range"));
                continue;
            }

            var rawDate = cols[mapping.DateColumnIndex].Trim();
            var desc = cols[mapping.DescriptionColumnIndex].Trim();
            var rawAmt = cols[mapping.AmountColumnIndex].Trim();

            if (!TryParseFlexibleDate(rawDate, out var parsedDate))
            {
                errCount++;
                rows.Add(new ImportPreviewRow(i + 1, rawDate, desc, 0, currency, string.Empty, false, null, null, "Invalid date"));
                continue;
            }

            if (!TryParseLocalizedAmount(rawAmt, mapping.DecimalSeparator, out var decAmt) || decAmt == 0m)
            {
                errCount++;
                rows.Add(new ImportPreviewRow(i + 1, parsedDate, desc, 0, currency, string.Empty, false, null, null, "Invalid amount"));
                continue;
            }

            var amountMinor = string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase)
                ? (long)Math.Round(Math.Abs(decAmt) * 100m, MidpointRounding.AwayFromZero)
                : (long)Math.Round(Math.Abs(decAmt), MidpointRounding.AwayFromZero);

            var hashInput = $"{parsedDate}|{desc.ToUpperInvariant()}|{amountMinor}|{currency.ToUpperInvariant()}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)));
            var isDup = existingHashes.Contains(hash) || !seenInBatch.Add(hash);

            string? matchedCatId = null;
            string? matchedCatName = null;
            foreach (var rule in activeRules)
            {
                var matchResult = EvaluateRule(rule, desc, amountMinor);
                if (!matchResult.IsSuccess)
                {
                    return Result<ImportPreviewResult>.Fail(matchResult.Error!.Value);
                }

                if (matchResult.Value)
                {
                    matchedCatId = rule.TargetCategoryId;
                    categoryNames.TryGetValue(rule.TargetCategoryId, out matchedCatName);
                    break;
                }
            }

            if (isDup)
            {
                dupCount++;
            }
            else
            {
                validCount++;
            }

            rows.Add(new ImportPreviewRow(
                RowNumber: i + 1,
                EntryDate: parsedDate,
                Description: string.IsNullOrWhiteSpace(desc) ? "Imported Transaction" : desc,
                AmountMinor: amountMinor,
                Currency: currency.ToUpperInvariant(),
                ImportHash: hash,
                IsDuplicate: isDup,
                MatchedCategoryId: matchedCatId,
                MatchedCategoryName: matchedCatName,
                ErrorReason: null));
        }

        return Result<ImportPreviewResult>.Ok(new ImportPreviewResult(
            SourceFileName: Path.GetFileName(filePath),
            SourceFileSha256: fileSha256,
            TotalRows: rows.Count,
            ValidRows: validCount,
            DuplicateRows: dupCount,
            ErrorRows: errCount,
            Rows: rows));
    }

    public Task<Result<ImportCommitResult>> CommitImportAsync(
        string vaultId,
        string targetAccountId,
        string offsetAccountId,
        ImportPreviewResult preview,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default)
    {
        return taskRunner.RunAsync($"import_{vaultId}", async (p, token) =>
        {
            var batchId = $"imp_{Guid.NewGuid():N}";
            var toImport = preview.Rows.Where(r => !r.IsDuplicate && r.ErrorReason is null).ToList();
            var imported = 0;
            var failed = preview.ErrorRows;

            for (var i = 0; i < toImport.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var row = toImport[i];

                var req = new PostJournalEntryRequest(
                    VaultId: vaultId,
                    EntryDate: row.EntryDate,
                    Description: row.Description,
                    EntryType: EntryType.Standard,
                    Lines:
                    [
                        new JournalLineInput(offsetAccountId, row.MatchedCategoryId, LineDirection.Debit, row.AmountMinor, row.Currency, row.AmountMinor, "1", "Statement Import"),
                        new JournalLineInput(targetAccountId, row.MatchedCategoryId, LineDirection.Credit, row.AmountMinor, row.Currency, row.AmountMinor, "1", "Statement Import")
                    ],
                    ImportHash: row.ImportHash,
                    Notes: $"Batch {batchId}");

                var postRes = await ledgerService.PostJournalEntryAsync(req, token).ConfigureAwait(false);
                if (postRes.IsSuccess)
                {
                    imported++;
                }
                else
                {
                    failed++;
                }

                var pct = toImport.Count == 0 ? 100 : (int)((i + 1) * 100L / toImport.Count);
                p.Report(new TaskProgress($"import_{vaultId}", "Import.Stage.Posting", i + 1, toImport.Count, pct));
            }

            await auditLogService.AppendAsync(vaultId, AuditEventCodes.ImportCompleted, "import_batch", batchId, null, token).ConfigureAwait(false);
            return Result<ImportCommitResult>.Ok(new ImportCommitResult(batchId, imported, preview.DuplicateRows, failed));
        }, progress, ct);
    }

    public async Task<Result<IReadOnlyList<AutoRule>>> ListAutoRulesAsync(string vaultId, CancellationToken ct = default)
    {
        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<IReadOnlyList<AutoRule>>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, priority, match_field, match_operator, match_pattern, target_category_id, target_tags_json, is_enabled
            FROM auto_rules
            ORDER BY priority ASC, name ASC;
            """;

        var list = new List<AutoRule>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new AutoRule(
                Id: r.GetString(0),
                Name: r.GetString(1),
                Priority: r.GetInt32(2),
                MatchField: Enum.TryParse<MatchField>(r.GetString(3).Replace("_", string.Empty, StringComparison.Ordinal), true, out var mf) ? mf : MatchField.Description,
                MatchOperator: Enum.TryParse<MatchOperator>(r.GetString(4), true, out var mo) ? mo : MatchOperator.Contains,
                MatchPattern: r.GetString(5),
                TargetCategoryId: r.GetString(6),
                TargetTagsJson: r.IsDBNull(7) ? null : r.GetString(7),
                IsEnabled: r.GetInt32(8) == 1));
        }

        return Result<IReadOnlyList<AutoRule>>.Ok(list);
    }

    public async Task<Result<AutoRule>> SaveAutoRuleAsync(SaveAutoRuleRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.MatchPattern) || string.IsNullOrWhiteSpace(request.TargetCategoryId))
        {
            return Result<AutoRule>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        if (request.MatchOperator == MatchOperator.Regex)
        {
            try
            {
                _ = new Regex(request.MatchPattern, RegexOptions.IgnoreCase, RegexHardTimeout);
            }
            catch (ArgumentException)
            {
                return Result<AutoRule>.Fail(ErrorCodes.ImportSchemaInvalid, ErrorI18nKeys.ImportSchemaInvalid);
            }
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(request.VaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<AutoRule>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            var id = string.IsNullOrWhiteSpace(request.RuleId) ? $"rule_{Guid.NewGuid():N}" : request.RuleId;
            var fieldSql = request.MatchField switch
            {
                MatchField.RefCode => "REF_CODE",
                MatchField.Amount => "AMOUNT",
                _ => "DESCRIPTION"
            };
            var opSql = request.MatchOperator.ToString().ToUpperInvariant();

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO auto_rules (id, name, priority, match_field, match_operator, match_pattern, target_category_id, target_tags_json, is_enabled)
                VALUES (@id, @name, @priority, @field, @op, @pattern, @catId, NULL, @enabled)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    priority = excluded.priority,
                    match_field = excluded.match_field,
                    match_operator = excluded.match_operator,
                    match_pattern = excluded.match_pattern,
                    target_category_id = excluded.target_category_id,
                    is_enabled = excluded.is_enabled;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", request.Name.Trim());
            cmd.Parameters.AddWithValue("@priority", request.Priority);
            cmd.Parameters.AddWithValue("@field", fieldSql);
            cmd.Parameters.AddWithValue("@op", opSql);
            cmd.Parameters.AddWithValue("@pattern", request.MatchPattern);
            cmd.Parameters.AddWithValue("@catId", request.TargetCategoryId);
            cmd.Parameters.AddWithValue("@enabled", request.IsEnabled ? 1 : 0);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<AutoRule>.Ok(new AutoRule(id, request.Name.Trim(), request.Priority, request.MatchField, request.MatchOperator, request.MatchPattern, request.TargetCategoryId, null, request.IsEnabled));
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteAutoRuleAsync(string vaultId, string ruleId, CancellationToken ct = default)
    {
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Unit>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM auto_rules WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", ruleId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<IReadOnlyList<ImportTemplateRecord>>> ListImportTemplatesAsync(string vaultId, CancellationToken ct = default)
    {
        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<IReadOnlyList<ImportTemplateRecord>>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, delimiter, encoding, date_format, decimal_separator, column_map_json, skip_header_rows
            FROM import_templates
            ORDER BY name ASC;
            """;

        var list = new List<ImportTemplateRecord>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var id = r.GetString(0);
            var name = r.GetString(1);
            var delimiter = r.GetString(2);
            var encoding = r.GetString(3);
            var dateFormat = r.GetString(4);
            var decimalSep = r.GetString(5);
            var colMapJson = r.GetString(6);
            var skipRows = r.GetInt32(7);

            CsvColumnMapping mapping;
            try
            {
                mapping = JsonSerializer.Deserialize<CsvColumnMapping>(colMapJson)
                    ?? new CsvColumnMapping(delimiter, 0, 1, 2, skipRows, encoding, decimalSep);
            }
            catch (JsonException)
            {
                mapping = new CsvColumnMapping(delimiter, 0, 1, 2, skipRows, encoding, decimalSep);
            }

            list.Add(new ImportTemplateRecord(id, name, delimiter, encoding, dateFormat, decimalSep, mapping, skipRows));
        }

        return Result<IReadOnlyList<ImportTemplateRecord>>.Ok(list);
    }

    public async Task<Result<ImportTemplateRecord>> SaveImportTemplateAsync(SaveImportTemplateRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.VaultId) || string.IsNullOrWhiteSpace(request.Name))
        {
            return Result<ImportTemplateRecord>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(request.VaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<ImportTemplateRecord>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            var id = string.IsNullOrWhiteSpace(request.TemplateId) ? $"tpl_{Guid.NewGuid():N}" : request.TemplateId;
            var trimmedName = request.Name.Trim();
            var m = request.ColumnMapping;
            var json = JsonSerializer.Serialize(m);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO import_templates (id, name, delimiter, encoding, date_format, decimal_separator, column_map_json, skip_header_rows)
                VALUES (@id, @name, @delim, @enc, @dfmt, @dsep, @map, @skip)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    delimiter = excluded.delimiter,
                    encoding = excluded.encoding,
                    date_format = excluded.date_format,
                    decimal_separator = excluded.decimal_separator,
                    column_map_json = excluded.column_map_json,
                    skip_header_rows = excluded.skip_header_rows;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", trimmedName);
            cmd.Parameters.AddWithValue("@delim", string.IsNullOrEmpty(m.Delimiter) ? "," : m.Delimiter);
            cmd.Parameters.AddWithValue("@enc", string.IsNullOrWhiteSpace(m.EncodingName) ? "utf-8" : m.EncodingName);
            cmd.Parameters.AddWithValue("@dfmt", string.IsNullOrWhiteSpace(request.DateFormat) ? "yyyy-MM-dd" : request.DateFormat);
            cmd.Parameters.AddWithValue("@dsep", string.IsNullOrWhiteSpace(m.DecimalSeparator) ? "." : m.DecimalSeparator);
            cmd.Parameters.AddWithValue("@map", json);
            cmd.Parameters.AddWithValue("@skip", Math.Max(0, m.SkipHeaderRows));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<ImportTemplateRecord>.Ok(new ImportTemplateRecord(
                id, trimmedName, m.Delimiter, m.EncodingName, request.DateFormat, m.DecimalSeparator, m, m.SkipHeaderRows));
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            return Result<ImportTemplateRecord>.Fail(ErrorCodes.ConflictDuplicateName, ErrorI18nKeys.ConflictDuplicateName);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteImportTemplateAsync(string vaultId, string templateId, CancellationToken ct = default)
    {
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Unit>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM import_templates WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", templateId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public static bool TryParseLocalizedAmount(string raw, string decimalSeparator, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var cleaned = raw.Trim()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("₫", string.Empty, StringComparison.Ordinal)
            .Replace("$", string.Empty, StringComparison.Ordinal);

        if (decimalSeparator == ",")
        {
            // Vietnamese / European format: 1.250.000,50 -> 1250000.50
            cleaned = cleaned.Replace(".", string.Empty, StringComparison.Ordinal)
                             .Replace(",", ".", StringComparison.Ordinal);
        }
        else
        {
            // US format: 1,250,000.50 -> 1250000.50
            cleaned = cleaned.Replace(",", string.Empty, StringComparison.Ordinal);
        }

        return decimal.TryParse(
            cleaned,
            NumberStyles.Number | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out amount);
    }

    public static Result<bool> EvaluateRule(AutoRule rule, string description, long amountMinor)
    {
        var subject = rule.MatchField == MatchField.Amount
            ? amountMinor.ToString(CultureInfo.InvariantCulture)
            : description;

        switch (rule.MatchOperator)
        {
            case MatchOperator.Equals:
                return Result<bool>.Ok(string.Equals(subject, rule.MatchPattern, StringComparison.OrdinalIgnoreCase));

            case MatchOperator.Contains:
                return Result<bool>.Ok(subject.Contains(rule.MatchPattern, StringComparison.OrdinalIgnoreCase));

            case MatchOperator.Regex:
                try
                {
                    var isMatch = Regex.IsMatch(subject, rule.MatchPattern, RegexOptions.IgnoreCase, RegexHardTimeout);
                    return Result<bool>.Ok(isMatch);
                }
                catch (RegexMatchTimeoutException)
                {
                    return Result<bool>.Fail(ErrorCodes.ImportRegexTimeout, ErrorI18nKeys.ImportRegexTimeout);
                }

            case MatchOperator.Range:
                var parts = rule.MatchPattern.Split('-');
                if (parts.Length == 2
                    && long.TryParse(parts[0].Trim(), out var min)
                    && long.TryParse(parts[1].Trim(), out var max))
                {
                    return Result<bool>.Ok(amountMinor >= min && amountMinor <= max);
                }
                return Result<bool>.Ok(false);

            default:
                return Result<bool>.Ok(false);
        }
    }

    private static Encoding ResolveEncoding(byte[] bytes, string? encodingName)
    {
        // Detect UTF-8 BOM first.
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8;
        }

        if (string.Equals(encodingName, "windows-1258", StringComparison.OrdinalIgnoreCase))
        {
            return Encoding.GetEncoding(1258);
        }

        return Encoding.UTF8;
    }

    private static List<IReadOnlyList<string>> ReadXlsxRows(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        using var workbook = new XLWorkbook(ms);
        var ws = workbook.Worksheets.First();
        var usedRange = ws.RangeUsed();
        if (usedRange is null)
        {
            return [];
        }

        var colCount = usedRange.ColumnCount();
        var rows = new List<IReadOnlyList<string>>();
        foreach (var row in usedRange.Rows())
        {
            var values = new string[colCount];
            var hasAny = false;
            for (var c = 0; c < colCount; c++)
            {
                var cell = row.Cell(c + 1);
                string cellText;
                if (cell.DataType == XLDataType.DateTime)
                {
                    cellText = cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }
                else
                {
                    cellText = cell.GetFormattedString().Trim();
                }

                values[c] = cellText;
                if (!string.IsNullOrEmpty(cellText))
                {
                    hasAny = true;
                }
            }

            if (hasAny)
            {
                rows.Add(values);
            }
        }

        return rows;
    }

    private static bool TryParseFlexibleDate(string raw, out string isoDate)
    {
        string[] formats = ["yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy", "dd-MM-yyyy", "yyyy/MM/dd"];
        if (DateOnly.TryParseExact(raw, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            || DateOnly.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
        {
            isoDate = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return true;
        }

        isoDate = string.Empty;
        return false;
    }

    private static List<string> SplitCsvLine(string line, char delimiter)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == delimiter && !inQuotes)
            {
                result.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(ch);
            }
        }

        result.Add(sb.ToString());
        return result;
    }
}
