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
/// Manages accounts/wallets with SQLite-computed balances from posted/reconciled journal_lines,
/// optimistic locking, audit logging, and optional double-entry opening balance posting.
/// </summary>
public sealed class AccountService(
    ISqliteConnectionFactory connectionFactory,
    ILedgerService ledgerService,
    ILogger<AccountService> logger) : IAccountService
{
    private const string OpeningEquityIdPrefix = "sys-opening-equity-";

    public async Task<Result<IReadOnlyList<AccountSummary>>> ListAccountsAsync(
        string vaultId,
        bool includeArchived = false,
        CancellationToken ct = default)
    {
        if (Guards.Required(vaultId, "vaultId") is { } err)
        {
            return Result<IReadOnlyList<AccountSummary>>.Fail(err);
        }

        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<IReadOnlyList<AccountSummary>>.Fail(
                connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
        }

        try
        {
            await using var connection = connResult.Value;
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT a.id, a.name, a.type, a.sub_type, a.currency, a.currency_exponent,
                       a.is_liquid, a.is_archived, a.version, a.created_at, a.updated_at,
                       COALESCE(SUM(
                           CASE
                               WHEN je.id IS NULL THEN 0
                               WHEN a.type IN ('ASSET', 'EXPENSE') THEN
                                   CASE WHEN jl.direction = 'DEBIT' THEN jl.amount_minor ELSE -jl.amount_minor END
                               ELSE
                                   CASE WHEN jl.direction = 'CREDIT' THEN jl.amount_minor ELSE -jl.amount_minor END
                           END
                       ), 0) AS balance_minor
                FROM accounts a
                LEFT JOIN journal_lines jl ON jl.account_id = a.id
                LEFT JOIN journal_entries je ON je.id = jl.entry_id AND je.status IN ('POSTED', 'RECONCILED', 'REVERSED')
                WHERE (@include_archived = 1 OR a.is_archived = 0)
                  AND a.id NOT LIKE @sys_prefix
                GROUP BY a.id, a.name, a.type, a.sub_type, a.currency, a.currency_exponent,
                         a.is_liquid, a.is_archived, a.version, a.created_at, a.updated_at
                ORDER BY a.is_archived ASC, a.type ASC, a.name COLLATE NOCASE ASC;
                """;
            cmd.Parameters.AddWithValue("@include_archived", includeArchived ? 1 : 0);
            cmd.Parameters.AddWithValue("@sys_prefix", OpeningEquityIdPrefix + "%");

            var list = new List<AccountSummary>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var account = ReadAccount(reader);
                var balanceMinor = reader.GetInt64(11);
                list.Add(new AccountSummary(account, balanceMinor));
            }

            return Result<IReadOnlyList<AccountSummary>>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure listing accounts (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<IReadOnlyList<AccountSummary>>(ex);
        }
    }

    public async Task<Result<AccountSummary>> CreateAccountAsync(
        CreateAccountRequest request,
        CancellationToken ct = default)
    {
        var guard = Guards.Required(request.VaultId, "vaultId")
            ?? Guards.Required(request.Name, "accountName");
        if (guard is { } guardErr)
        {
            return Result<AccountSummary>.Fail(guardErr);
        }

        if (request.OpeningBalanceMinor < 0)
        {
            return ErrorCatalog.Fail<AccountSummary>(ErrorCodes.ValidationInvalidAmount);
        }

        var currency = string.IsNullOrWhiteSpace(request.Currency)
            ? "VND"
            : request.Currency.Trim().ToUpperInvariant();
        if (currency is not ("VND" or "USD"))
        {
            return ErrorCatalog.Fail<AccountSummary>(ErrorCodes.ValidationCurrencyMismatch);
        }

        var openingDate = string.IsNullOrWhiteSpace(request.OpeningDate)
            ? DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd")
            : request.OpeningDate.Trim();
        if (Guards.IsoDate(openingDate, "openingDate") is { } dateErr)
        {
            return Result<AccountSummary>.Fail(dateErr);
        }

        var exponent = currency == "USD" ? 2 : 0;
        var trimmedName = request.Name.Trim();
        var accountId = EntityId.New();
        var equityAccountId = OpeningEquityIdPrefix + currency.ToLowerInvariant();
        var now = DateTimeOffset.UtcNow.ToString("O");

        Account created;
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(request.VaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<AccountSummary>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            await using (var dupCmd = connection.CreateCommand())
            {
                dupCmd.Transaction = tx;
                dupCmd.CommandText = """
                    SELECT COUNT(*) FROM accounts
                    WHERE LOWER(name) = LOWER(@name) AND is_archived = 0 AND id NOT LIKE @sys_prefix;
                    """;
                dupCmd.Parameters.AddWithValue("@name", trimmedName);
                dupCmd.Parameters.AddWithValue("@sys_prefix", OpeningEquityIdPrefix + "%");
                var exists = Convert.ToInt32(await dupCmd.ExecuteScalarAsync(ct).ConfigureAwait(false)) > 0;
                if (exists)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<AccountSummary>(ErrorCodes.ConflictDuplicateName);
                }
            }

            var typeText = ToDbType(request.Type);
            var subTypeText = ToDbSubType(request.SubType);

            await using (var insertCmd = connection.CreateCommand())
            {
                insertCmd.Transaction = tx;
                insertCmd.CommandText = """
                    INSERT INTO accounts (
                        id, name, type, sub_type, currency, currency_exponent,
                        is_liquid, is_archived, version, created_at, updated_at
                    ) VALUES (
                        @id, @name, @type, @sub_type, @currency, @exponent,
                        @is_liquid, 0, 1, @created_at, @updated_at
                    );
                    """;
                insertCmd.Parameters.AddWithValue("@id", accountId);
                insertCmd.Parameters.AddWithValue("@name", trimmedName);
                insertCmd.Parameters.AddWithValue("@type", typeText);
                insertCmd.Parameters.AddWithValue("@sub_type", subTypeText);
                insertCmd.Parameters.AddWithValue("@currency", currency);
                insertCmd.Parameters.AddWithValue("@exponent", exponent);
                insertCmd.Parameters.AddWithValue("@is_liquid", request.IsLiquid ? 1 : 0);
                insertCmd.Parameters.AddWithValue("@created_at", now);
                insertCmd.Parameters.AddWithValue("@updated_at", now);
                await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (request.OpeningBalanceMinor > 0)
            {
                // Resolve vault base currency for multi-currency base_amount_minor snapshot.
                var baseCurrency = currency;
                await using (var metaCmd = connection.CreateCommand())
                {
                    metaCmd.Transaction = tx;
                    metaCmd.CommandText = "SELECT base_currency FROM vault_metadata LIMIT 1;";
                    if (await metaCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is string bc)
                    {
                        baseCurrency = bc.ToUpperInvariant();
                    }
                }

                var (baseAmountMinor, fxRateSnapshot) = await ConvertToBaseAsync(
                    connection, tx, request.OpeningBalanceMinor, currency, baseCurrency, ct).ConfigureAwait(false);

                // Ensure system Equity account exists for balanced opening entries.
                await using (var eqCmd = connection.CreateCommand())
                {
                    eqCmd.Transaction = tx;
                    eqCmd.CommandText = """
                        INSERT OR IGNORE INTO accounts (
                            id, name, type, sub_type, currency, currency_exponent,
                            is_liquid, is_archived, version, created_at, updated_at
                        ) VALUES (
                            @id, @name, 'EQUITY', 'SAVINGS', @currency, @exponent,
                            0, 0, 1, @created_at, @updated_at
                        );
                        """;
                    eqCmd.Parameters.AddWithValue("@id", equityAccountId);
                    eqCmd.Parameters.AddWithValue("@name", $"Opening Balances Equity ({currency})");
                    eqCmd.Parameters.AddWithValue("@currency", currency);
                    eqCmd.Parameters.AddWithValue("@exponent", exponent);
                    eqCmd.Parameters.AddWithValue("@created_at", now);
                    eqCmd.Parameters.AddWithValue("@updated_at", now);
                    await eqCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                // Post balanced OPENING journal entry atomically inside the same SQLite transaction.
                var entryId = EntityId.New();
                var isDebitNormal = request.Type is AccountType.Asset or AccountType.Expense;
                await using (var jeCmd = connection.CreateCommand())
                {
                    jeCmd.Transaction = tx;
                    jeCmd.CommandText = """
                        INSERT INTO journal_entries (
                            id, entry_date, description, status, entry_type,
                            reversed_entry_id, import_batch_id, recurring_rule_id, import_hash,
                            notes, version, created_at, updated_at
                        ) VALUES (
                            @id, @entry_date, @description, 'POSTED', 'OPENING',
                            NULL, NULL, NULL, NULL,
                            NULL, 1, @now, @now
                        );
                        """;
                    jeCmd.Parameters.AddWithValue("@id", entryId);
                    jeCmd.Parameters.AddWithValue("@entry_date", openingDate);
                    jeCmd.Parameters.AddWithValue("@description", $"Opening balance: {trimmedName}");
                    jeCmd.Parameters.AddWithValue("@now", now);
                    await jeCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await InsertOpeningLineAsync(
                    connection, tx, entryId, accountId,
                    isDebitNormal ? "DEBIT" : "CREDIT",
                    request.OpeningBalanceMinor, currency, baseAmountMinor, fxRateSnapshot, "Opening balance", ct).ConfigureAwait(false);
                await InsertOpeningLineAsync(
                    connection, tx, entryId, equityAccountId,
                    isDebitNormal ? "CREDIT" : "DEBIT",
                    request.OpeningBalanceMinor, currency, baseAmountMinor, fxRateSnapshot, "Opening balance offset", ct).ConfigureAwait(false);
            }

            await InsertAuditLogAsync(
                connection,
                tx,
                AuditEventCodes.AccountCreated,
                "account",
                accountId,
                $"{{\"type\":\"{typeText}\",\"currency\":\"{currency}\"}}",
                ct).ConfigureAwait(false);

            await tx.CommitAsync(ct).ConfigureAwait(false);

            created = new Account(
                Id: accountId,
                Name: trimmedName,
                Type: request.Type,
                SubType: request.SubType,
                Currency: currency,
                CurrencyExponent: exponent,
                IsLiquid: request.IsLiquid,
                IsArchived: false,
                Version: 1,
                CreatedAt: now,
                UpdatedAt: now);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure creating account (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<AccountSummary>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }

        _ = ledgerService; // Kept for DI/constructor compatibility
        return Result<AccountSummary>.Ok(new AccountSummary(created, request.OpeningBalanceMinor));
    }

    public async Task<Result<AccountSummary>> UpdateAccountAsync(
        UpdateAccountRequest request,
        CancellationToken ct = default)
    {
        var guard = Guards.Required(request.VaultId, "vaultId")
            ?? Guards.Required(request.AccountId, "accountId")
            ?? Guards.Required(request.Name, "accountName")
            ?? Guards.NonNegativeVersion(request.ExpectedVersion, "expectedVersion");
        if (guard is { } guardErr)
        {
            return Result<AccountSummary>.Fail(guardErr);
        }

        var trimmedName = request.Name.Trim();
        var now = DateTimeOffset.UtcNow.ToString("O");

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(request.VaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<AccountSummary>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            var existing = await ReadAccountByIdAsync(connection, tx, request.AccountId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await tx.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<AccountSummary>(ErrorCodes.IoFileNotFound);
            }

            await using (var dupCmd = connection.CreateCommand())
            {
                dupCmd.Transaction = tx;
                dupCmd.CommandText = "SELECT COUNT(*) FROM accounts WHERE LOWER(name) = LOWER(@name) AND id != @id;";
                dupCmd.Parameters.AddWithValue("@name", trimmedName);
                dupCmd.Parameters.AddWithValue("@id", request.AccountId);
                var dupCount = Convert.ToInt32(await dupCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                if (dupCount > 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<AccountSummary>(ErrorCodes.ConflictDuplicateName);
                }
            }

            var subTypeText = ToDbSubType(request.SubType);
            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE accounts
                    SET name = @name,
                        sub_type = @sub_type,
                        is_liquid = @is_liquid,
                        version = version + 1,
                        updated_at = @updated_at
                    WHERE id = @id AND version = @expected_version;
                    """;
                cmd.Parameters.AddWithValue("@name", trimmedName);
                cmd.Parameters.AddWithValue("@sub_type", subTypeText);
                cmd.Parameters.AddWithValue("@is_liquid", request.IsLiquid ? 1 : 0);
                cmd.Parameters.AddWithValue("@updated_at", now);
                cmd.Parameters.AddWithValue("@id", request.AccountId);
                cmd.Parameters.AddWithValue("@expected_version", request.ExpectedVersion);

                var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (rows == 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<AccountSummary>(ErrorCodes.ConflictOptimisticLock);
                }
            }

            await InsertAuditLogAsync(
                connection,
                tx,
                AuditEventCodes.AccountUpdated,
                "account",
                request.AccountId,
                $"{{\"version\":{request.ExpectedVersion + 1}}}",
                ct).ConfigureAwait(false);

            var balance = await ComputeBalanceAsync(connection, tx, existing.Id, existing.Type, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);

            return Result<AccountSummary>.Ok(new AccountSummary(
                existing with
                {
                    Name = trimmedName,
                    SubType = request.SubType,
                    IsLiquid = request.IsLiquid,
                    Version = existing.Version + 1,
                    UpdatedAt = now
                },
                balance));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure updating account (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<AccountSummary>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Account>> SetArchivedAsync(
        string vaultId,
        string accountId,
        bool isArchived,
        int expectedVersion,
        CancellationToken ct = default)
    {
        var guard = Guards.Required(vaultId, "vaultId")
            ?? Guards.Required(accountId, "accountId")
            ?? Guards.NonNegativeVersion(expectedVersion, "expectedVersion");
        if (guard is { } guardErr)
        {
            return Result<Account>.Fail(guardErr);
        }

        var now = DateTimeOffset.UtcNow.ToString("O");
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<Account>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            var existing = await ReadAccountByIdAsync(connection, tx, accountId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await tx.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<Account>(ErrorCodes.IoFileNotFound);
            }

            if (isArchived && existing.Type is AccountType.Asset or AccountType.Liability)
            {
                await using var balCmd = connection.CreateCommand();
                balCmd.Transaction = tx;
                balCmd.CommandText = """
                    SELECT COALESCE(SUM(
                        CASE
                            WHEN a.type = 'ASSET' THEN
                                CASE WHEN jl.direction = 'DEBIT' THEN jl.amount_minor ELSE -jl.amount_minor END
                            ELSE
                                CASE WHEN jl.direction = 'CREDIT' THEN jl.amount_minor ELSE -jl.amount_minor END
                        END
                    ), 0)
                    FROM accounts a
                    LEFT JOIN journal_lines jl ON jl.account_id = a.id
                    LEFT JOIN journal_entries je ON je.id = jl.entry_id AND je.status IN ('POSTED', 'RECONCILED', 'REVERSED')
                    WHERE a.id = @id;
                    """;
                balCmd.Parameters.AddWithValue("@id", accountId);
                var currentBal = Convert.ToInt64(await balCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                if (currentBal != 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<Account>(
                        ErrorCodes.LedgerAccountNonZeroBalance,
                        new Dictionary<string, string>
                        {
                            ["balanceMinor"] = currentBal.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            ["currency"] = existing.Currency
                        });
                }
            }

            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE accounts
                    SET is_archived = @is_archived,
                        version = version + 1,
                        updated_at = @updated_at
                    WHERE id = @id AND version = @expected_version;
                    """;
                cmd.Parameters.AddWithValue("@is_archived", isArchived ? 1 : 0);
                cmd.Parameters.AddWithValue("@updated_at", now);
                cmd.Parameters.AddWithValue("@id", accountId);
                cmd.Parameters.AddWithValue("@expected_version", expectedVersion);

                var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (rows == 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<Account>(ErrorCodes.ConflictOptimisticLock);
                }
            }

            await InsertAuditLogAsync(
                connection,
                tx,
                AuditEventCodes.AccountArchived,
                "account",
                accountId,
                $"{{\"isArchived\":{(isArchived ? "true" : "false")}}}",
                ct).ConfigureAwait(false);

            await tx.CommitAsync(ct).ConfigureAwait(false);

            return Result<Account>.Ok(existing with
            {
                IsArchived = isArchived,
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
            logger.LogError(ex, "SQLite failure archiving account (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<Account>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteAccountAsync(
        string vaultId,
        string accountId,
        int expectedVersion,
        CancellationToken ct = default)
    {
        var guard = Guards.Required(vaultId, "vaultId")
            ?? Guards.Required(accountId, "accountId")
            ?? Guards.NonNegativeVersion(expectedVersion, "expectedVersion");
        if (guard is { } guardErr)
        {
            return Result<Unit>.Fail(guardErr);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<Unit>.Fail(connResult.Error ?? ErrorCatalog.Create(ErrorCodes.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            var existing = await ReadAccountByIdAsync(connection, tx, accountId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await tx.RollbackAsync(ct).ConfigureAwait(false);
                return ErrorCatalog.Fail<Unit>(ErrorCodes.IoFileNotFound);
            }

            // Check if the account has any non-opening (real) journal lines.
            // Auto-generated OPENING entries are safe to clean up atomically if the user deletes a newly created wallet.
            await using (var refCmd = connection.CreateCommand())
            {
                refCmd.Transaction = tx;
                refCmd.CommandText = """
                    SELECT COUNT(*)
                    FROM journal_lines jl
                    INNER JOIN journal_entries je ON je.id = jl.entry_id
                    WHERE jl.account_id = @id
                      AND je.entry_type != 'OPENING';
                    """;
                refCmd.Parameters.AddWithValue("@id", accountId);
                var realUsageCount = Convert.ToInt64(await refCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                if (realUsageCount > 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<Unit>(ErrorCodes.LedgerAccountHasEntries);
                }
            }

            // Collect any OPENING entry IDs tied exclusively to this account and delete them cleanly (lines + entry)
            // so double-entry balance (Σ Debit == Σ Credit) and Opening Balances Equity remain exact.
            var openingEntryIds = new List<string>();
            await using (var openCmd = connection.CreateCommand())
            {
                openCmd.Transaction = tx;
                openCmd.CommandText = """
                    SELECT DISTINCT je.id
                    FROM journal_entries je
                    INNER JOIN journal_lines jl ON jl.entry_id = je.id
                    WHERE jl.account_id = @id
                      AND je.entry_type = 'OPENING';
                    """;
                openCmd.Parameters.AddWithValue("@id", accountId);
                await using var r = await openCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    openingEntryIds.Add(r.GetString(0));
                }
            }

            foreach (var openingId in openingEntryIds)
            {
                await using (var delLines = connection.CreateCommand())
                {
                    delLines.Transaction = tx;
                    delLines.CommandText = "DELETE FROM journal_lines WHERE entry_id = @eid;";
                    delLines.Parameters.AddWithValue("@eid", openingId);
                    await delLines.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await using (var delEntry = connection.CreateCommand())
                {
                    delEntry.Transaction = tx;
                    delEntry.CommandText = "DELETE FROM journal_entries WHERE id = @eid;";
                    delEntry.Parameters.AddWithValue("@eid", openingId);
                    await delEntry.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            await using (var delCmd = connection.CreateCommand())
            {
                delCmd.Transaction = tx;
                delCmd.CommandText = "DELETE FROM accounts WHERE id = @id AND version = @expected_version;";
                delCmd.Parameters.AddWithValue("@id", accountId);
                delCmd.Parameters.AddWithValue("@expected_version", expectedVersion);

                var rows = await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (rows == 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return ErrorCatalog.Fail<Unit>(ErrorCodes.ConflictOptimisticLock);
                }
            }

            await InsertAuditLogAsync(
                connection,
                tx,
                AuditEventCodes.AccountArchived,
                "account",
                accountId,
                "{\"deleted\":true}",
                ct).ConfigureAwait(false);

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return Result<Unit>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "SQLite failure deleting account (code {Code}).", ex.SqliteErrorCode);
            return MapSqliteError<Unit>(ex);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    private static async Task InsertOpeningLineAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        string entryId,
        string accountId,
        string direction,
        long amountMinor,
        string currency,
        long baseAmountMinor,
        string exchangeRateSnapshot,
        string memo,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO journal_lines (
                id, entry_id, account_id, category_id, direction,
                amount_minor, currency, base_amount_minor, exchange_rate_snapshot, memo
            ) VALUES (
                @id, @entry_id, @account_id, NULL, @direction,
                @amount_minor, @currency, @base_amount_minor, @fx, @memo
            );
            """;
        cmd.Parameters.AddWithValue("@id", EntityId.New());
        cmd.Parameters.AddWithValue("@entry_id", entryId);
        cmd.Parameters.AddWithValue("@account_id", accountId);
        cmd.Parameters.AddWithValue("@direction", direction);
        cmd.Parameters.AddWithValue("@amount_minor", amountMinor);
        cmd.Parameters.AddWithValue("@currency", currency);
        cmd.Parameters.AddWithValue("@base_amount_minor", baseAmountMinor);
        cmd.Parameters.AddWithValue("@fx", exchangeRateSnapshot);
        cmd.Parameters.AddWithValue("@memo", memo);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<(long BaseAmountMinor, string RateText)> ConvertToBaseAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        long amountMinor,
        string currency,
        string baseCurrency,
        CancellationToken ct)
    {
        if (string.Equals(currency, baseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return (amountMinor, "1");
        }

        var rate = await FxRateService.ResolveRateAsync(connection, tx, currency, baseCurrency, ct).ConfigureAwait(false);
        var baseMinor = LedgerVault.Domain.Primitives.CurrencyConverter.ConvertMinor(amountMinor, currency, baseCurrency, rate);
        return (baseMinor, LedgerVault.Domain.Primitives.CurrencyConverter.FormatRate(rate));
    }

    private static async Task<Account?> ReadAccountByIdAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        string accountId,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT id, name, type, sub_type, currency, currency_exponent,
                   is_liquid, is_archived, version, created_at, updated_at
            FROM accounts
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", accountId);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadAccount(reader) : null;
    }

    private static async Task<long> ComputeBalanceAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        string accountId,
        AccountType type,
        CancellationToken ct)
    {
        var isDebitNormal = type is AccountType.Asset or AccountType.Expense;
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = isDebitNormal
            ? """
              SELECT COALESCE(SUM(CASE WHEN jl.direction = 'DEBIT' THEN jl.amount_minor ELSE -jl.amount_minor END), 0)
              FROM journal_lines jl
              INNER JOIN journal_entries je ON je.id = jl.entry_id
              WHERE jl.account_id = @account_id AND je.status IN ('POSTED', 'RECONCILED', 'REVERSED');
              """
            : """
              SELECT COALESCE(SUM(CASE WHEN jl.direction = 'CREDIT' THEN jl.amount_minor ELSE -jl.amount_minor END), 0)
              FROM journal_lines jl
              INNER JOIN journal_entries je ON je.id = jl.entry_id
              WHERE jl.account_id = @account_id AND je.status IN ('POSTED', 'RECONCILED', 'REVERSED');
              """;
        cmd.Parameters.AddWithValue("@account_id", accountId);
        var raw = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt64(raw);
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

    private static Account ReadAccount(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        Name: reader.GetString(1),
        Type: ParseType(reader.GetString(2)),
        SubType: ParseSubType(reader.GetString(3)),
        Currency: reader.GetString(4),
        CurrencyExponent: reader.GetInt32(5),
        IsLiquid: reader.GetInt32(6) != 0,
        IsArchived: reader.GetInt32(7) != 0,
        Version: reader.GetInt32(8),
        CreatedAt: reader.GetString(9),
        UpdatedAt: reader.GetString(10));

    private static string ToDbType(AccountType type) => type switch
    {
        AccountType.Asset => "ASSET",
        AccountType.Liability => "LIABILITY",
        AccountType.Equity => "EQUITY",
        AccountType.Income => "INCOME",
        AccountType.Expense => "EXPENSE",
        _ => "ASSET"
    };

    private static AccountType ParseType(string value) => value.ToUpperInvariant() switch
    {
        "LIABILITY" => AccountType.Liability,
        "EQUITY" => AccountType.Equity,
        "INCOME" => AccountType.Income,
        "EXPENSE" => AccountType.Expense,
        _ => AccountType.Asset
    };

    private static string ToDbSubType(AccountSubType subType) => subType switch
    {
        AccountSubType.Cash => "CASH",
        AccountSubType.Bank => "BANK",
        AccountSubType.CreditCard => "CREDIT_CARD",
        AccountSubType.Savings => "SAVINGS",
        AccountSubType.Investment => "INVESTMENT",
        AccountSubType.Gold => "GOLD",
        AccountSubType.Loan => "LOAN",
        _ => "BANK"
    };

    private static AccountSubType ParseSubType(string value) => value.ToUpperInvariant() switch
    {
        "CASH" => AccountSubType.Cash,
        "CREDIT_CARD" => AccountSubType.CreditCard,
        "SAVINGS" => AccountSubType.Savings,
        "INVESTMENT" => AccountSubType.Investment,
        "GOLD" => AccountSubType.Gold,
        "LOAN" => AccountSubType.Loan,
        _ => AccountSubType.Bank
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
