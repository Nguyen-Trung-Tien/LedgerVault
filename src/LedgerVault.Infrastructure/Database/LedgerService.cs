using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Validation;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using LedgerVault.Domain.Primitives;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

/// <summary>
/// Transactional double-entry ledger service enforcing:
/// - Σ Debit == Σ Credit in base minor units before write
/// - Explicit SQLite transaction wrapping multi-table writes (Transfer, Split, Reversal, Void)
/// - Single-Writer Gate (SemaphoreSlim(1,1))
/// - Optimistic Locking (WHERE id = @id AND version = @expectedVersion)
/// - Append-only audit_logs inside the same atomic transaction
/// - 100% parameterized queries & zero hard-coded UI error text
/// </summary>
public sealed class LedgerService(
    ISqliteConnectionFactory connectionFactory,
    ILogger<LedgerService> logger) : ILedgerService
{
    public async Task<Result<IReadOnlyList<JournalEntrySummary>>> ListJournalEntriesAsync(
        string vaultId,
        string? searchQuery = null,
        int limit = 200,
        CancellationToken ct = default,
        int offset = 0)
    {
        if (Guards.Required(vaultId, "vaultId") is { } guardErr)
        {
            return Result<IReadOnlyList<JournalEntrySummary>>.Fail(guardErr);
        }

        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<IReadOnlyList<JournalEntrySummary>>.Fail(
                connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        var boundedLimit = Math.Clamp(limit, 1, 1000);
        var boundedOffset = Math.Max(0, offset);
        var hasSearch = !string.IsNullOrWhiteSpace(searchQuery);
        var pattern = hasSearch ? $"%{searchQuery!.Trim()}%" : "%";

        try
        {
            await using var connection = connResult.Value;
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT je.id, je.entry_date, je.description, je.status, je.entry_type,
                       je.reversed_entry_id, je.import_batch_id, je.recurring_rule_id,
                       je.import_hash, je.notes, je.version, je.created_at, je.updated_at,
                       COALESCE(SUM(CASE WHEN jl.direction = 'DEBIT' THEN jl.base_amount_minor ELSE 0 END), 0) AS total_debit_minor,
                       COALESCE((SELECT base_currency FROM vault_metadata LIMIT 1), 'VND') AS currency,
                       COUNT(jl.id) AS line_count,
                       COALESCE(GROUP_CONCAT(DISTINCT a.name), '') AS accounts_summary
                FROM journal_entries je
                LEFT JOIN journal_lines jl ON jl.entry_id = je.id
                LEFT JOIN accounts a ON a.id = jl.account_id
                WHERE (@has_search = 0 OR je.description LIKE @pattern OR COALESCE(je.notes, '') LIKE @pattern)
                GROUP BY je.id, je.entry_date, je.description, je.status, je.entry_type,
                         je.reversed_entry_id, je.import_batch_id, je.recurring_rule_id,
                         je.import_hash, je.notes, je.version, je.created_at, je.updated_at
                ORDER BY je.entry_date DESC, je.created_at DESC
                LIMIT @limit OFFSET @offset;
                """;
            cmd.Parameters.AddWithValue("@has_search", hasSearch ? 1 : 0);
            cmd.Parameters.AddWithValue("@pattern", pattern);
            cmd.Parameters.AddWithValue("@limit", boundedLimit);
            cmd.Parameters.AddWithValue("@offset", boundedOffset);

            var results = new List<JournalEntrySummary>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var entry = new JournalEntry(
                    Id: reader.GetString(0),
                    EntryDate: reader.GetString(1),
                    Description: reader.GetString(2),
                    Status: ParseEntryStatus(reader.GetString(3)),
                    EntryType: ParseEntryType(reader.GetString(4)),
                    ReversedEntryId: reader.IsDBNull(5) ? null : reader.GetString(5),
                    ImportBatchId: reader.IsDBNull(6) ? null : reader.GetString(6),
                    RecurringRuleId: reader.IsDBNull(7) ? null : reader.GetString(7),
                    ImportHash: reader.IsDBNull(8) ? null : reader.GetString(8),
                    Notes: reader.IsDBNull(9) ? null : reader.GetString(9),
                    Version: reader.GetInt32(10),
                    CreatedAt: reader.GetString(11),
                    UpdatedAt: reader.GetString(12));

                results.Add(new JournalEntrySummary(
                    Entry: entry,
                    TotalDebitMinor: reader.GetInt64(13),
                    Currency: reader.GetString(14),
                    LineCount: reader.GetInt32(15),
                    AccountsSummary: reader.GetString(16)));
            }

            return Result<IReadOnlyList<JournalEntrySummary>>.Ok(results);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure listing journal entries (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<IReadOnlyList<JournalEntrySummary>>(ex);
        }
    }

    public async Task<Result<PagedResult<JournalEntrySummary>>> ListJournalEntriesPagedAsync(
        string vaultId,
        string? searchQuery = null,
        string? statusFilter = null,
        string? entryTypeFilter = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default,
        string? entryDateFilter = null,
        string? accountNameFilter = null)
    {
        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<PagedResult<JournalEntrySummary>>.Fail(
                connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        var safePageSize = Math.Clamp(pageSize, 1, 200);
        var safePage = Math.Max(1, page);
        var offset = (safePage - 1) * safePageSize;
        var hasSearch = !string.IsNullOrWhiteSpace(searchQuery);
        var pattern = hasSearch ? $"%{searchQuery!.Trim()}%" : "%";
        var hasStatus = !string.IsNullOrWhiteSpace(statusFilter) && !string.Equals(statusFilter, "ALL", StringComparison.OrdinalIgnoreCase);
        var hasType = !string.IsNullOrWhiteSpace(entryTypeFilter) && !string.Equals(entryTypeFilter, "ALL", StringComparison.OrdinalIgnoreCase);
        var hasDate = !string.IsNullOrWhiteSpace(entryDateFilter);
        var hasAcc = !string.IsNullOrWhiteSpace(accountNameFilter);
        var accPattern = hasAcc ? $"%{accountNameFilter!.Trim()}%" : "%";

        try
        {
            await using var connection = connResult.Value;

            int totalCount;
            await using (var countCmd = connection.CreateCommand())
            {
                countCmd.CommandText = """
                    SELECT COUNT(*)
                    FROM journal_entries je
                    WHERE (@has_search = 0 OR je.description LIKE @pattern OR COALESCE(je.notes, '') LIKE @pattern
                           OR EXISTS (SELECT 1 FROM journal_lines jls INNER JOIN accounts asrc ON asrc.id = jls.account_id WHERE jls.entry_id = je.id AND asrc.name LIKE @pattern))
                      AND (@has_status = 0 OR je.status = @status)
                      AND (@has_type = 0 OR je.entry_type = @entry_type)
                      AND (@has_date = 0 OR je.entry_date = @entry_date)
                      AND (@has_acc = 0 OR EXISTS (SELECT 1 FROM journal_lines jl2 INNER JOIN accounts a2 ON a2.id = jl2.account_id WHERE jl2.entry_id = je.id AND a2.name LIKE @acc_pattern));
                    """;
                countCmd.Parameters.AddWithValue("@has_search", hasSearch ? 1 : 0);
                countCmd.Parameters.AddWithValue("@pattern", pattern);
                countCmd.Parameters.AddWithValue("@has_status", hasStatus ? 1 : 0);
                countCmd.Parameters.AddWithValue("@status", (statusFilter ?? string.Empty).ToUpperInvariant());
                countCmd.Parameters.AddWithValue("@has_type", hasType ? 1 : 0);
                countCmd.Parameters.AddWithValue("@entry_type", (entryTypeFilter ?? string.Empty).ToUpperInvariant());
                countCmd.Parameters.AddWithValue("@has_date", hasDate ? 1 : 0);
                countCmd.Parameters.AddWithValue("@entry_date", entryDateFilter?.Trim() ?? string.Empty);
                countCmd.Parameters.AddWithValue("@has_acc", hasAcc ? 1 : 0);
                countCmd.Parameters.AddWithValue("@acc_pattern", accPattern);
                totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
            }

            // Paginate entry IDs first via composite index, then join lines/accounts for only the current page (50k+ scale SLA)
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                WITH paged AS (
                    SELECT je.id, je.entry_date, je.created_at
                    FROM journal_entries je
                    WHERE (@has_search = 0 OR je.description LIKE @pattern OR COALESCE(je.notes, '') LIKE @pattern
                           OR EXISTS (SELECT 1 FROM journal_lines jls INNER JOIN accounts asrc ON asrc.id = jls.account_id WHERE jls.entry_id = je.id AND asrc.name LIKE @pattern))
                      AND (@has_status = 0 OR je.status = @status)
                      AND (@has_type = 0 OR je.entry_type = @entry_type)
                      AND (@has_date = 0 OR je.entry_date = @entry_date)
                      AND (@has_acc = 0 OR EXISTS (SELECT 1 FROM journal_lines jl2 INNER JOIN accounts a2 ON a2.id = jl2.account_id WHERE jl2.entry_id = je.id AND a2.name LIKE @acc_pattern))
                    ORDER BY je.entry_date DESC, je.created_at DESC
                    LIMIT @limit OFFSET @offset
                )
                SELECT je.id, je.entry_date, je.description, je.status, je.entry_type,
                       je.reversed_entry_id, je.import_batch_id, je.recurring_rule_id,
                       je.import_hash, je.notes, je.version, je.created_at, je.updated_at,
                       COALESCE(SUM(CASE WHEN jl.direction = 'DEBIT' THEN jl.base_amount_minor ELSE 0 END), 0) AS total_debit_minor,
                       COALESCE((SELECT base_currency FROM vault_metadata LIMIT 1), 'VND') AS currency,
                       COUNT(jl.id) AS line_count,
                       COALESCE(GROUP_CONCAT(DISTINCT a.name), '') AS accounts_summary
                FROM paged p
                INNER JOIN journal_entries je ON je.id = p.id
                LEFT JOIN journal_lines jl ON jl.entry_id = je.id
                LEFT JOIN accounts a ON a.id = jl.account_id
                GROUP BY je.id, je.entry_date, je.description, je.status, je.entry_type,
                         je.reversed_entry_id, je.import_batch_id, je.recurring_rule_id,
                         je.import_hash, je.notes, je.version, je.created_at, je.updated_at
                ORDER BY je.entry_date DESC, je.created_at DESC;
                """;
            cmd.Parameters.AddWithValue("@has_search", hasSearch ? 1 : 0);
            cmd.Parameters.AddWithValue("@pattern", pattern);
            cmd.Parameters.AddWithValue("@has_status", hasStatus ? 1 : 0);
            cmd.Parameters.AddWithValue("@status", (statusFilter ?? string.Empty).ToUpperInvariant());
            cmd.Parameters.AddWithValue("@has_type", hasType ? 1 : 0);
            cmd.Parameters.AddWithValue("@entry_type", (entryTypeFilter ?? string.Empty).ToUpperInvariant());
            cmd.Parameters.AddWithValue("@has_date", hasDate ? 1 : 0);
            cmd.Parameters.AddWithValue("@entry_date", entryDateFilter?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("@has_acc", hasAcc ? 1 : 0);
            cmd.Parameters.AddWithValue("@acc_pattern", accPattern);
            cmd.Parameters.AddWithValue("@limit", safePageSize);
            cmd.Parameters.AddWithValue("@offset", offset);

            var results = new List<JournalEntrySummary>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var entry = new JournalEntry(
                    Id: reader.GetString(0),
                    EntryDate: reader.GetString(1),
                    Description: reader.GetString(2),
                    Status: ParseEntryStatus(reader.GetString(3)),
                    EntryType: ParseEntryType(reader.GetString(4)),
                    ReversedEntryId: reader.IsDBNull(5) ? null : reader.GetString(5),
                    ImportBatchId: reader.IsDBNull(6) ? null : reader.GetString(6),
                    RecurringRuleId: reader.IsDBNull(7) ? null : reader.GetString(7),
                    ImportHash: reader.IsDBNull(8) ? null : reader.GetString(8),
                    Notes: reader.IsDBNull(9) ? null : reader.GetString(9),
                    Version: reader.GetInt32(10),
                    CreatedAt: reader.GetString(11),
                    UpdatedAt: reader.GetString(12));

                results.Add(new JournalEntrySummary(
                    Entry: entry,
                    TotalDebitMinor: reader.GetInt64(13),
                    Currency: reader.GetString(14),
                    LineCount: reader.GetInt32(15),
                    AccountsSummary: reader.GetString(16)));
            }

            return Result<PagedResult<JournalEntrySummary>>.Ok(
                new PagedResult<JournalEntrySummary>(results, totalCount, safePage, safePageSize));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure listing paged journal entries (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<PagedResult<JournalEntrySummary>>(ex);
        }
    }

    public async Task<Result<JournalEntry>> PostJournalEntryAsync(
        PostJournalEntryRequest request,
        CancellationToken ct = default)
    {
        if (Guards.ValidatePostJournalEntry(request) is { } validationError)
        {
            return Result<JournalEntry>.Fail(validationError);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(request.VaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<JournalEntry>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            var entryId = EntityId.New();
            var now = DateTimeOffset.UtcNow.ToString("O");
            var entryTypeText = ToDbEntryType(request.EntryType);

            await using (var insertEntry = connection.CreateCommand())
            {
                insertEntry.Transaction = transaction;
                insertEntry.CommandText = """
                    INSERT INTO journal_entries (
                        id, entry_date, description, status, entry_type,
                        reversed_entry_id, import_batch_id, recurring_rule_id,
                        import_hash, notes, version, created_at, updated_at
                    ) VALUES (
                        @id, @entry_date, @description, 'POSTED', @entry_type,
                        NULL, @import_batch_id, @recurring_rule_id,
                        @import_hash, @notes, 1, @created_at, @updated_at
                    );
                    """;
                insertEntry.Parameters.AddWithValue("@id", entryId);
                insertEntry.Parameters.AddWithValue("@entry_date", request.EntryDate);
                insertEntry.Parameters.AddWithValue("@description", request.Description.Trim());
                insertEntry.Parameters.AddWithValue("@entry_type", entryTypeText);
                insertEntry.Parameters.AddWithValue("@import_batch_id", (object?)request.ImportBatchId ?? DBNull.Value);
                insertEntry.Parameters.AddWithValue("@recurring_rule_id", (object?)request.RecurringRuleId ?? DBNull.Value);
                insertEntry.Parameters.AddWithValue("@import_hash", (object?)request.ImportHash ?? DBNull.Value);
                insertEntry.Parameters.AddWithValue("@notes", (object?)request.Notes ?? DBNull.Value);
                insertEntry.Parameters.AddWithValue("@created_at", now);
                insertEntry.Parameters.AddWithValue("@updated_at", now);
                await insertEntry.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            var baseCurrency = await FxRateService.ReadBaseCurrencyAsync(connection, transaction, ct).ConfigureAwait(false);
            foreach (var line in request.Lines)
            {
                await using var accCurCmd = connection.CreateCommand();
                accCurCmd.Transaction = transaction;
                accCurCmd.CommandText = "SELECT currency, is_archived FROM accounts WHERE id = @id LIMIT 1;";
                accCurCmd.Parameters.AddWithValue("@id", line.AccountId);
                await using (var accReader = await accCurCmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
                {
                    if (await accReader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        var accCurrency = accReader.GetString(0);
                        var isArchived = accReader.GetInt32(1) == 1;
                        if (!string.Equals(accCurrency, line.Currency, StringComparison.OrdinalIgnoreCase))
                        {
                            await transaction.RollbackAsync(ct).ConfigureAwait(false);
                            return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ValidationCurrencyMismatch);
                        }

                        if (isArchived && request.EntryType != EntryType.Reversal)
                        {
                            await transaction.RollbackAsync(ct).ConfigureAwait(false);
                            return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerAccountArchived);
                        }
                    }
                }

                await InsertJournalLineAsync(connection, transaction, entryId, line, ct).ConfigureAwait(false);

                // Record canonical major-per-major FX snapshot into exchange_rates when posting foreign currency lines
                if (!string.Equals(line.Currency, baseCurrency, StringComparison.OrdinalIgnoreCase)
                    && LedgerVault.Domain.Primitives.CurrencyConverter.TryParsePositiveRate(line.ExchangeRateSnapshot, out var parsedRate)
                    && LedgerVault.Domain.Primitives.CurrencyConverter.IsBaseAmountConsistent(
                        line.AmountMinor, line.Currency, line.BaseAmountMinor, baseCurrency, parsedRate, toleranceMinor: 2))
                {
                    await FxRateService.RecordTransactionRateIfForeignAsync(
                        connection, transaction, line.Currency, baseCurrency, parsedRate, request.EntryDate, now, ct).ConfigureAwait(false);
                }
            }

            await InsertAuditLogAsync(
                connection,
                transaction,
                AuditEventCodes.EntryPosted,
                "journal_entry",
                entryId,
                $"{{\"entryType\":\"{entryTypeText}\",\"lineCount\":{request.Lines.Count}}}",
                ct).ConfigureAwait(false);

            await transaction.CommitAsync(ct).ConfigureAwait(false);

            return Result<JournalEntry>.Ok(new JournalEntry(
                Id: entryId,
                EntryDate: request.EntryDate,
                Description: request.Description.Trim(),
                Status: EntryStatus.Posted,
                EntryType: request.EntryType,
                ReversedEntryId: null,
                ImportBatchId: request.ImportBatchId,
                RecurringRuleId: request.RecurringRuleId,
                ImportHash: request.ImportHash,
                Notes: request.Notes,
                Version: 1,
                CreatedAt: now,
                UpdatedAt: now));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure posting journal entry (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<JournalEntry>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<JournalEntry>> UpdateJournalEntryAsync(
        UpdateJournalEntryRequest request,
        CancellationToken ct = default)
    {
        if (Guards.ValidateUpdateJournalEntry(request) is { } validationError)
        {
            return Result<JournalEntry>.Fail(validationError);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(request.VaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<JournalEntry>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            var existing = await ReadEntryAsync(connection, transaction, request.EntryId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.IoFileNotFound);
            }

            if (existing.Status == EntryStatus.Reconciled)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerReconciledLocked);
            }

            if (existing.Status == EntryStatus.Reversed || existing.Status == EntryStatus.Voided)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerAlreadyReversed);
            }

            if (existing.EntryType is EntryType.Reversal or EntryType.Opening)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerSystemEntryLocked);
            }

            if (request.Lines is { Count: > 0 })
            {
                var lineValidation = Guards.ValidatePostJournalEntry(new PostJournalEntryRequest(
                    VaultId: request.VaultId,
                    EntryDate: request.EntryDate,
                    Description: request.Description,
                    EntryType: request.Lines.Count > 2 ? EntryType.Split : existing.EntryType,
                    Lines: request.Lines));
                if (lineValidation is { } err)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return Result<JournalEntry>.Fail(err);
                }

                foreach (var line in request.Lines)
                {
                    await using var accCurCmd = connection.CreateCommand();
                    accCurCmd.Transaction = transaction;
                    accCurCmd.CommandText = "SELECT currency FROM accounts WHERE id = @id LIMIT 1;";
                    accCurCmd.Parameters.AddWithValue("@id", line.AccountId);
                    if (await accCurCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string accCurrency
                        && !string.Equals(accCurrency, line.Currency, StringComparison.OrdinalIgnoreCase))
                    {
                        await transaction.RollbackAsync(ct).ConfigureAwait(false);
                        return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ValidationCurrencyMismatch);
                    }
                }
            }

            var now = DateTimeOffset.UtcNow.ToString("O");
            var nextEntryType = request.Lines is { Count: > 2 }
                ? EntryType.Split
                : (request.Lines is { Count: 2 } && existing.EntryType == EntryType.Split ? EntryType.Standard : existing.EntryType);
            await using (var updateCmd = connection.CreateCommand())
            {
                updateCmd.Transaction = transaction;
                updateCmd.CommandText = """
                    UPDATE journal_entries
                    SET entry_date = @entry_date,
                        description = @description,
                        entry_type = @entry_type,
                        notes = @notes,
                        version = version + 1,
                        updated_at = @updated_at
                    WHERE id = @id AND version = @expected_version;
                    """;
                updateCmd.Parameters.AddWithValue("@entry_date", request.EntryDate);
                updateCmd.Parameters.AddWithValue("@description", request.Description.Trim());
                updateCmd.Parameters.AddWithValue("@entry_type", ToDbEntryType(nextEntryType));
                updateCmd.Parameters.AddWithValue("@notes", (object?)request.Notes ?? DBNull.Value);
                updateCmd.Parameters.AddWithValue("@updated_at", now);
                updateCmd.Parameters.AddWithValue("@id", request.EntryId);
                updateCmd.Parameters.AddWithValue("@expected_version", request.ExpectedVersion);

                var rows = await updateCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (rows == 0)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ConflictOptimisticLock);
                }
            }

            if (request.Lines is { Count: > 0 })
            {
                await using (var delLines = connection.CreateCommand())
                {
                    delLines.Transaction = transaction;
                    delLines.CommandText = "DELETE FROM journal_lines WHERE entry_id = @entry_id;";
                    delLines.Parameters.AddWithValue("@entry_id", request.EntryId);
                    await delLines.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                foreach (var line in request.Lines)
                {
                    await InsertJournalLineAsync(connection, transaction, request.EntryId, line, ct).ConfigureAwait(false);
                }
            }

            await InsertAuditLogAsync(
                connection,
                transaction,
                AuditEventCodes.EntryUpdated,
                "journal_entry",
                request.EntryId,
                $"{{\"version\":{request.ExpectedVersion + 1},\"linesUpdated\":{(request.Lines is { Count: > 0 } ? "true" : "false")}}}",
                ct).ConfigureAwait(false);

            await transaction.CommitAsync(ct).ConfigureAwait(false);

            return Result<JournalEntry>.Ok(existing with
            {
                EntryDate = request.EntryDate,
                Description = request.Description.Trim(),
                EntryType = nextEntryType,
                Notes = request.Notes,
                Version = existing.Version + 1,
                UpdatedAt = now
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure updating journal entry (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<JournalEntry>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<JournalEntry>> UnreconcileEntryAsync(
        string vaultId,
        string entryId,
        int expectedVersion,
        CancellationToken ct = default)
    {
        var guard = Guards.Required(vaultId, "vaultId")
            ?? Guards.Required(entryId, "entryId")
            ?? Guards.NonNegativeVersion(expectedVersion, "expectedVersion");
        if (guard is { } guardErr)
        {
            return Result<JournalEntry>.Fail(guardErr);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<JournalEntry>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            var existing = await ReadEntryAsync(connection, transaction, entryId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.IoFileNotFound);
            }

            if (existing.Status != EntryStatus.Reconciled)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ConflictOptimisticLock);
            }

            var now = DateTimeOffset.UtcNow.ToString("O");
            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = """
                    UPDATE journal_entries
                    SET status = 'POSTED',
                        version = version + 1,
                        updated_at = @updated_at
                    WHERE id = @id AND version = @expected_version AND status = 'RECONCILED';
                    """;
                cmd.Parameters.AddWithValue("@updated_at", now);
                cmd.Parameters.AddWithValue("@id", entryId);
                cmd.Parameters.AddWithValue("@expected_version", expectedVersion);
                var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (rows == 0)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ConflictOptimisticLock);
                }
            }

            await InsertAuditLogAsync(
                connection,
                transaction,
                AuditEventCodes.ReconcileUnlock,
                "journal_entry",
                entryId,
                $"{{\"version\":{expectedVersion + 1}}}",
                ct).ConfigureAwait(false);

            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return Result<JournalEntry>.Ok(existing with
            {
                Status = EntryStatus.Posted,
                Version = existing.Version + 1,
                UpdatedAt = now
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure unreconciling entry (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<JournalEntry>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<JournalEntry>> ReconcileEntryAsync(
        string vaultId,
        string entryId,
        int expectedVersion,
        CancellationToken ct = default)
    {
        var guard = Guards.Required(vaultId, "vaultId")
            ?? Guards.Required(entryId, "entryId")
            ?? Guards.NonNegativeVersion(expectedVersion, "expectedVersion");
        if (guard is { } guardErr)
        {
            return Result<JournalEntry>.Fail(guardErr);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<JournalEntry>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            var existing = await ReadEntryAsync(connection, transaction, entryId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.IoFileNotFound);
            }

            var now = DateTimeOffset.UtcNow.ToString("O");
            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = """
                    UPDATE journal_entries
                    SET status = 'RECONCILED',
                        version = version + 1,
                        updated_at = @updated_at
                    WHERE id = @id AND version = @expected_version AND status = 'POSTED';
                    """;
                cmd.Parameters.AddWithValue("@updated_at", now);
                cmd.Parameters.AddWithValue("@id", entryId);
                cmd.Parameters.AddWithValue("@expected_version", expectedVersion);

                var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (rows == 0)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return existing.Status == EntryStatus.Reconciled
                        ? ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerReconciledLocked)
                        : ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ConflictOptimisticLock);
                }
            }

            await InsertAuditLogAsync(
                connection,
                transaction,
                AuditEventCodes.ReconcileLock,
                "journal_entry",
                entryId,
                $"{{\"version\":{expectedVersion + 1}}}",
                ct).ConfigureAwait(false);

            await transaction.CommitAsync(ct).ConfigureAwait(false);

            return Result<JournalEntry>.Ok(existing with
            {
                Status = EntryStatus.Reconciled,
                Version = existing.Version + 1,
                UpdatedAt = now
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure reconciling entry (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<JournalEntry>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<JournalEntry>> ReverseEntryAsync(
        string vaultId,
        string entryId,
        string reversalDate,
        int expectedVersion,
        CancellationToken ct = default)
    {
        var guard = Guards.Required(vaultId, "vaultId")
            ?? Guards.Required(entryId, "entryId")
            ?? Guards.IsoDate(reversalDate, "reversalDate")
            ?? Guards.NonNegativeVersion(expectedVersion, "expectedVersion");
        if (guard is { } guardErr)
        {
            return Result<JournalEntry>.Fail(guardErr);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<JournalEntry>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            var existing = await ReadEntryAsync(connection, transaction, entryId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.IoFileNotFound);
            }

            if (existing.Status == EntryStatus.Reversed || existing.Status == EntryStatus.Voided)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerAlreadyReversed);
            }

            if (existing.EntryType is EntryType.Reversal or EntryType.Opening)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerSystemEntryLocked);
            }

            var originalLines = await ReadLinesAsync(connection, transaction, entryId, ct).ConfigureAwait(false);
            var now = DateTimeOffset.UtcNow.ToString("O");

            // Mark original entry as REVERSED using optimistic lock.
            await using (var updateOriginal = connection.CreateCommand())
            {
                updateOriginal.Transaction = transaction;
                updateOriginal.CommandText = """
                    UPDATE journal_entries
                    SET status = 'REVERSED',
                        version = version + 1,
                        updated_at = @updated_at
                    WHERE id = @id AND version = @expected_version;
                    """;
                updateOriginal.Parameters.AddWithValue("@updated_at", now);
                updateOriginal.Parameters.AddWithValue("@id", entryId);
                updateOriginal.Parameters.AddWithValue("@expected_version", expectedVersion);

                var rows = await updateOriginal.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (rows == 0)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ConflictOptimisticLock);
                }
            }

            var reversalId = EntityId.New();
            await using (var insertReversal = connection.CreateCommand())
            {
                insertReversal.Transaction = transaction;
                insertReversal.CommandText = """
                    INSERT INTO journal_entries (
                        id, entry_date, description, status, entry_type,
                        reversed_entry_id, import_batch_id, recurring_rule_id,
                        import_hash, notes, version, created_at, updated_at
                    ) VALUES (
                        @id, @entry_date, @description, 'POSTED', 'REVERSAL',
                        @reversed_entry_id, NULL, NULL,
                        NULL, @notes, 1, @created_at, @updated_at
                    );
                    """;
                insertReversal.Parameters.AddWithValue("@id", reversalId);
                insertReversal.Parameters.AddWithValue("@entry_date", reversalDate);
                insertReversal.Parameters.AddWithValue("@description", $"REVERSAL:{existing.Id}");
                insertReversal.Parameters.AddWithValue("@reversed_entry_id", existing.Id);
                insertReversal.Parameters.AddWithValue("@notes", (object?)existing.Notes ?? DBNull.Value);
                insertReversal.Parameters.AddWithValue("@created_at", now);
                insertReversal.Parameters.AddWithValue("@updated_at", now);
                await insertReversal.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            foreach (var line in originalLines)
            {
                var invertedDirection = line.Direction == LineDirection.Debit
                    ? LineDirection.Credit
                    : LineDirection.Debit;

                await InsertJournalLineAsync(
                    connection,
                    transaction,
                    reversalId,
                    new JournalLineInput(
                        line.AccountId,
                        line.CategoryId,
                        invertedDirection,
                        line.AmountMinor,
                        line.Currency,
                        line.BaseAmountMinor,
                        line.ExchangeRateSnapshot,
                        line.Memo),
                    ct).ConfigureAwait(false);
            }

            await InsertAuditLogAsync(
                connection,
                transaction,
                AuditEventCodes.EntryReversal,
                "journal_entry",
                entryId,
                $"{{\"reversalEntryId\":\"{reversalId}\"}}",
                ct).ConfigureAwait(false);

            await transaction.CommitAsync(ct).ConfigureAwait(false);

            return Result<JournalEntry>.Ok(new JournalEntry(
                Id: reversalId,
                EntryDate: reversalDate,
                Description: $"REVERSAL:{existing.Id}",
                Status: EntryStatus.Posted,
                EntryType: EntryType.Reversal,
                ReversedEntryId: existing.Id,
                ImportBatchId: null,
                RecurringRuleId: null,
                ImportHash: null,
                Notes: existing.Notes,
                Version: 1,
                CreatedAt: now,
                UpdatedAt: now));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure reversing journal entry (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<JournalEntry>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<JournalEntry>> VoidEntryAsync(
        string vaultId,
        string entryId,
        int expectedVersion,
        CancellationToken ct = default)
    {
        var guard = Guards.Required(vaultId, "vaultId")
            ?? Guards.Required(entryId, "entryId")
            ?? Guards.NonNegativeVersion(expectedVersion, "expectedVersion");
        if (guard is { } guardErr)
        {
            return Result<JournalEntry>.Fail(guardErr);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<JournalEntry>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            var existing = await ReadEntryAsync(connection, transaction, entryId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.IoFileNotFound);
            }

            if (existing.Status == EntryStatus.Reconciled)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerReconciledLocked);
            }

            if (existing.Status == EntryStatus.Reversed || existing.Status == EntryStatus.Voided)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerAlreadyReversed);
            }

            if (existing.EntryType is EntryType.Reversal or EntryType.Opening)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.LedgerSystemEntryLocked);
            }

            var now = DateTimeOffset.UtcNow.ToString("O");
            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = """
                    UPDATE journal_entries
                    SET status = 'VOIDED',
                        version = version + 1,
                        updated_at = @updated_at
                    WHERE id = @id AND version = @expected_version;
                    """;
                cmd.Parameters.AddWithValue("@updated_at", now);
                cmd.Parameters.AddWithValue("@id", entryId);
                cmd.Parameters.AddWithValue("@expected_version", expectedVersion);

                var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (rows == 0)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<JournalEntry>(ErrorCodes.ConflictOptimisticLock);
                }
            }

            await InsertAuditLogAsync(
                connection,
                transaction,
                AuditEventCodes.EntryVoid,
                "journal_entry",
                entryId,
                $"{{\"version\":{expectedVersion + 1}}}",
                ct).ConfigureAwait(false);

            await transaction.CommitAsync(ct).ConfigureAwait(false);

            return Result<JournalEntry>.Ok(existing with
            {
                Status = EntryStatus.Voided,
                Version = existing.Version + 1,
                UpdatedAt = now
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure voiding journal entry (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<JournalEntry>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<JournalEntry?>> GetEntryByIdAsync(
        string vaultId,
        string entryId,
        CancellationToken ct = default)
    {
        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<JournalEntry?>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        await using var connection = connResult.Value;
        var entry = await ReadEntryAsync(connection, transaction: null, entryId, ct).ConfigureAwait(false);
        return Result<JournalEntry?>.Ok(entry);
    }

    public async Task<Result<IReadOnlyList<JournalLine>>> GetEntryLinesAsync(
        string vaultId,
        string entryId,
        CancellationToken ct = default)
    {
        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<IReadOnlyList<JournalLine>>.Fail(
                connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        await using var connection = connResult.Value;
        var lines = await ReadLinesAsync(connection, transaction: null, entryId, ct).ConfigureAwait(false);
        return Result<IReadOnlyList<JournalLine>>.Ok(lines);
    }

    private static async Task InsertJournalLineAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string entryId,
        JournalLineInput line,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO journal_lines (
                id, entry_id, account_id, category_id, direction,
                amount_minor, currency, base_amount_minor, exchange_rate_snapshot, memo
            ) VALUES (
                @id, @entry_id, @account_id, @category_id, @direction,
                @amount_minor, @currency, @base_amount_minor, @exchange_rate_snapshot, @memo
            );
            """;
        cmd.Parameters.AddWithValue("@id", EntityId.New());
        cmd.Parameters.AddWithValue("@entry_id", entryId);
        cmd.Parameters.AddWithValue("@account_id", line.AccountId);
        cmd.Parameters.AddWithValue("@category_id", (object?)line.CategoryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@direction", line.Direction == LineDirection.Debit ? "DEBIT" : "CREDIT");
        cmd.Parameters.AddWithValue("@amount_minor", line.AmountMinor);
        cmd.Parameters.AddWithValue("@currency", line.Currency.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("@base_amount_minor", line.BaseAmountMinor);
        cmd.Parameters.AddWithValue("@exchange_rate_snapshot", line.ExchangeRateSnapshot);
        cmd.Parameters.AddWithValue("@memo", (object?)line.Memo ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertAuditLogAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string eventCode,
        string entityType,
        string entityId,
        string? metadataJson,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO audit_logs (id, occurred_at, event_code, entity_type, entity_id, metadata_json)
            VALUES (@id, @occurred_at, @event_code, @entity_type, @entity_id, @metadata_json);
            """;
        cmd.Parameters.AddWithValue("@id", EntityId.New());
        cmd.Parameters.AddWithValue("@occurred_at", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("@event_code", eventCode);
        cmd.Parameters.AddWithValue("@entity_type", entityType);
        cmd.Parameters.AddWithValue("@entity_id", entityId);
        cmd.Parameters.AddWithValue("@metadata_json", (object?)metadataJson ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<JournalEntry?> ReadEntryAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string entryId,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT id, entry_date, description, status, entry_type,
                   reversed_entry_id, import_batch_id, recurring_rule_id,
                   import_hash, notes, version, created_at, updated_at
            FROM journal_entries
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", entryId);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        return new JournalEntry(
            Id: reader.GetString(0),
            EntryDate: reader.GetString(1),
            Description: reader.GetString(2),
            Status: ParseEntryStatus(reader.GetString(3)),
            EntryType: ParseEntryType(reader.GetString(4)),
            ReversedEntryId: reader.IsDBNull(5) ? null : reader.GetString(5),
            ImportBatchId: reader.IsDBNull(6) ? null : reader.GetString(6),
            RecurringRuleId: reader.IsDBNull(7) ? null : reader.GetString(7),
            ImportHash: reader.IsDBNull(8) ? null : reader.GetString(8),
            Notes: reader.IsDBNull(9) ? null : reader.GetString(9),
            Version: reader.GetInt32(10),
            CreatedAt: reader.GetString(11),
            UpdatedAt: reader.GetString(12));
    }

    private static async Task<List<JournalLine>> ReadLinesAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string entryId,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT id, entry_id, account_id, category_id, direction,
                   amount_minor, currency, base_amount_minor, exchange_rate_snapshot, memo
            FROM journal_lines
            WHERE entry_id = @entry_id;
            """;
        cmd.Parameters.AddWithValue("@entry_id", entryId);

        var lines = new List<JournalLine>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            lines.Add(new JournalLine(
                Id: reader.GetString(0),
                EntryId: reader.GetString(1),
                AccountId: reader.GetString(2),
                CategoryId: reader.IsDBNull(3) ? null : reader.GetString(3),
                Direction: string.Equals(reader.GetString(4), "DEBIT", StringComparison.OrdinalIgnoreCase)
                    ? LineDirection.Debit
                    : LineDirection.Credit,
                AmountMinor: reader.GetInt64(5),
                Currency: reader.GetString(6),
                BaseAmountMinor: reader.GetInt64(7),
                ExchangeRateSnapshot: reader.GetString(8),
                Memo: reader.IsDBNull(9) ? null : reader.GetString(9)));
        }

        return lines;
    }

    private static string ToDbEntryType(EntryType type) => type switch
    {
        EntryType.Standard => "STANDARD",
        EntryType.Transfer => "TRANSFER",
        EntryType.Split => "SPLIT",
        EntryType.Opening => "OPENING",
        EntryType.Reversal => "REVERSAL",
        EntryType.Adjustment => "ADJUSTMENT",
        _ => "STANDARD"
    };

    private static EntryType ParseEntryType(string value) => value.ToUpperInvariant() switch
    {
        "TRANSFER" => EntryType.Transfer,
        "SPLIT" => EntryType.Split,
        "OPENING" => EntryType.Opening,
        "REVERSAL" => EntryType.Reversal,
        "ADJUSTMENT" => EntryType.Adjustment,
        _ => EntryType.Standard
    };

    private static EntryStatus ParseEntryStatus(string value) => value.ToUpperInvariant() switch
    {
        "DRAFT" => EntryStatus.Draft,
        "RECONCILED" => EntryStatus.Reconciled,
        "REVERSED" => EntryStatus.Reversed,
        "VOIDED" => EntryStatus.Voided,
        _ => EntryStatus.Posted
    };

    private static Result<T> MapSqliteError<T>(SqliteException ex) => ex.SqliteErrorCode switch
    {
        5 => ErrorCatalog.Fail<T>(ErrorCodes.DbBusy, isRetryable: true),
        19 => ErrorCatalog.Fail<T>(ErrorCodes.DbConstraintViolation),
        11 => ErrorCatalog.Fail<T>(ErrorCodes.DbCorrupt),
        26 => ErrorCatalog.Fail<T>(ErrorCodes.CryptoDecryptFailed),
        _ => ErrorCatalog.Fail<T>(ErrorCodes.InternalUnexpected)
    };
}
