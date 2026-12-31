using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class CategoryService(
    ISqliteConnectionFactory connectionFactory,
    ILogger<CategoryService> logger) : ICategoryService
{
    public async Task<Result<IReadOnlyList<Category>>> ListCategoriesAsync(
        string vaultId,
        CategoryKind? kind = null,
        CancellationToken ct = default)
    {
        var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connRes.IsSuccess || connRes.Value is null)
        {
            return Result<IReadOnlyList<Category>>.Fail(
                connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var conn = connRes.Value;
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = kind.HasValue
                ? """
                  SELECT id, parent_id, name, kind, is_essential, icon_key, color_token, sort_order
                  FROM categories
                  WHERE kind = @kind
                  ORDER BY sort_order ASC, name ASC;
                  """
                : """
                  SELECT id, parent_id, name, kind, is_essential, icon_key, color_token, sort_order
                  FROM categories
                  ORDER BY kind ASC, sort_order ASC, name ASC;
                  """;

            if (kind.HasValue)
            {
                cmd.Parameters.AddWithValue("@kind", kind.Value == CategoryKind.Income ? "INCOME" : "EXPENSE");
            }

            var list = new List<Category>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new Category(
                    Id: reader.GetString(0),
                    ParentId: reader.IsDBNull(1) ? null : reader.GetString(1),
                    Name: reader.GetString(2),
                    Kind: string.Equals(reader.GetString(3), "INCOME", StringComparison.OrdinalIgnoreCase)
                        ? CategoryKind.Income
                        : CategoryKind.Expense,
                    IsEssential: reader.GetInt32(4) == 1,
                    IconKey: reader.IsDBNull(5) ? null : reader.GetString(5),
                    ColorToken: reader.IsDBNull(6) ? null : reader.GetString(6),
                    SortOrder: reader.GetInt32(7)));
            }

            return Result<IReadOnlyList<Category>>.Ok(list);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to list categories for vault {VaultId}.", vaultId);
            return Result<IReadOnlyList<Category>>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
    }

    public async Task<Result<Category>> CreateCategoryAsync(
        string vaultId,
        string name,
        CategoryKind kind,
        bool isEssential = false,
        string? iconKey = null,
        CancellationToken ct = default,
        string? parentId = null)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return Result<Category>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        var normalizedParentId = string.IsNullOrWhiteSpace(parentId) ? null : parentId.Trim();

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Category>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            var kindText = kind == CategoryKind.Income ? "INCOME" : "EXPENSE";
            if (normalizedParentId is not null)
            {
                var parentCheck = await ValidateParentCategoryAsync(conn, null, normalizedParentId, kindText, ct).ConfigureAwait(false);
                if (parentCheck is { } parentErr)
                {
                    return Result<Category>.Fail(parentErr);
                }
            }

            var id = $"cat_{Guid.NewGuid():N}";
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO categories (id, parent_id, name, kind, is_essential, icon_key, color_token, sort_order)
                VALUES (@id, @parent, @name, @kind, @ess, @icon, NULL, 100);
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@parent", (object?)normalizedParentId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", trimmed);
            cmd.Parameters.AddWithValue("@kind", kindText);
            cmd.Parameters.AddWithValue("@ess", isEssential ? 1 : 0);
            cmd.Parameters.AddWithValue("@icon", (object?)iconKey ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await InsertCategoryAuditAsync(conn, "CATEGORY_CREATED", id, $"{{\"name\":\"{trimmed.Replace("\"", "\\\"")}\",\"kind\":\"{kindText}\"}}", ct).ConfigureAwait(false);

            return Result<Category>.Ok(new Category(id, normalizedParentId, trimmed, kind, isEssential, iconKey, null, 100));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to create category in vault {VaultId}.", vaultId);
            return Result<Category>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Category>> UpdateCategoryAsync(
        string vaultId,
        string categoryId,
        string name,
        CategoryKind kind,
        bool isEssential = false,
        string? iconKey = null,
        CancellationToken ct = default,
        string? parentId = null)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(categoryId) || string.IsNullOrWhiteSpace(trimmed))
        {
            return Result<Category>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        var normalizedParentId = string.IsNullOrWhiteSpace(parentId) ? null : parentId.Trim();
        if (string.Equals(normalizedParentId, categoryId, StringComparison.Ordinal))
        {
            return Result<Category>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connRes = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connRes.IsSuccess || connRes.Value is null)
            {
                return Result<Category>.Fail(
                    connRes.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var conn = connRes.Value;
            var kindText = kind == CategoryKind.Income ? "INCOME" : "EXPENSE";

            // Check existing kind; block switching Kind if category is already referenced
            string? existingKind = null;
            await using (var curCmd = conn.CreateCommand())
            {
                curCmd.CommandText = "SELECT kind FROM categories WHERE id = @id LIMIT 1;";
                curCmd.Parameters.AddWithValue("@id", categoryId);
                existingKind = await curCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
            }

            if (existingKind is null)
            {
                return Result<Category>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
            }

            if (!string.Equals(existingKind, kindText, StringComparison.OrdinalIgnoreCase))
            {
                var usage = await CountCategoryUsageAsync(conn, categoryId, ct).ConfigureAwait(false);
                if (usage > 0)
                {
                    return Result<Category>.Fail(new AppError(ErrorCodes.ValidationRequired, "Categories.Error.InUse"));
                }
            }

            if (normalizedParentId is not null)
            {
                var parentCheck = await ValidateParentCategoryAsync(conn, categoryId, normalizedParentId, kindText, ct).ConfigureAwait(false);
                if (parentCheck is { } parentErr)
                {
                    return Result<Category>.Fail(parentErr);
                }
            }

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE categories
                SET parent_id = @parent,
                    name = @name,
                    kind = @kind,
                    is_essential = @ess,
                    icon_key = @icon
                WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", categoryId);
            cmd.Parameters.AddWithValue("@parent", (object?)normalizedParentId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", trimmed);
            cmd.Parameters.AddWithValue("@kind", kindText);
            cmd.Parameters.AddWithValue("@ess", isEssential ? 1 : 0);
            cmd.Parameters.AddWithValue("@icon", (object?)iconKey ?? DBNull.Value);

            var affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (affected == 0)
            {
                return Result<Category>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
            }

            await InsertCategoryAuditAsync(conn, "CATEGORY_UPDATED", categoryId, $"{{\"name\":\"{trimmed.Replace("\"", "\\\"")}\",\"kind\":\"{kindText}\"}}", ct).ConfigureAwait(false);

            return Result<Category>.Ok(new Category(categoryId, normalizedParentId, trimmed, kind, isEssential, iconKey, null, 100));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to update category {CategoryId} in vault {VaultId}.", categoryId, vaultId);
            return Result<Category>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<Unit>> DeleteCategoryAsync(
        string vaultId,
        string categoryId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(categoryId))
        {
            return Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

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
            await using var checkCmd = conn.CreateCommand();
            checkCmd.CommandText = """
                SELECT (SELECT COUNT(*) FROM journal_lines WHERE category_id = @id)
                     + (SELECT COUNT(*) FROM budget_envelopes WHERE category_id = @id)
                     + (SELECT COUNT(*) FROM auto_rules WHERE target_category_id = @id)
                     + (SELECT COUNT(*) FROM categories WHERE parent_id = @id);
                """;
            checkCmd.Parameters.AddWithValue("@id", categoryId);
            var usageCount = Convert.ToInt64(await checkCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
            if (usageCount > 0)
            {
                return Result<Unit>.Fail(
                    new AppError(
                        ErrorCodes.ValidationRequired,
                        "Categories.Error.InUse"));
            }

            await using var delCmd = conn.CreateCommand();
            delCmd.CommandText = "DELETE FROM categories WHERE id = @id;";
            delCmd.Parameters.AddWithValue("@id", categoryId);
            await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await InsertCategoryAuditAsync(conn, "CATEGORY_DELETED", categoryId, null, ct).ConfigureAwait(false);

            return Result<Unit>.Ok(Unit.Value);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to delete category {CategoryId} in vault {VaultId}.", categoryId, vaultId);
            return Result<Unit>.Fail(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    private static async Task<long> CountCategoryUsageAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string categoryId,
        CancellationToken ct)
    {
        await using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = """
            SELECT (SELECT COUNT(*) FROM journal_lines WHERE category_id = @id)
                 + (SELECT COUNT(*) FROM budget_envelopes WHERE category_id = @id)
                 + (SELECT COUNT(*) FROM auto_rules WHERE target_category_id = @id)
                 + (SELECT COUNT(*) FROM categories WHERE parent_id = @id);
            """;
        checkCmd.Parameters.AddWithValue("@id", categoryId);
        return Convert.ToInt64(await checkCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    private static async Task<AppError?> ValidateParentCategoryAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string? selfCategoryId,
        string parentId,
        string expectedKind,
        CancellationToken ct)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(selfCategoryId))
        {
            visited.Add(selfCategoryId);
        }

        string? currentId = parentId;
        var depth = 0;
        while (!string.IsNullOrEmpty(currentId))
        {
            if (++depth > 32 || !visited.Add(currentId))
            {
                return ErrorCatalog.Create(ErrorCodes.ValidationRequired);
            }

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT parent_id, kind FROM categories WHERE id = @id LIMIT 1;";
            cmd.Parameters.AddWithValue("@id", currentId);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return ErrorCatalog.Create(ErrorCodes.ValidationRequired);
            }

            var kind = reader.GetString(1);
            if (depth == 1 && !string.Equals(kind, expectedKind, StringComparison.OrdinalIgnoreCase))
            {
                return ErrorCatalog.Create(ErrorCodes.ValidationRequired);
            }

            currentId = reader.IsDBNull(0) ? null : reader.GetString(0);
        }

        return null;
    }

    private static async Task InsertCategoryAuditAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string eventCode,
        string categoryId,
        string? metadataJson,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO audit_logs (id, occurred_at, event_code, entity_type, entity_id, metadata_json)
            VALUES (@id, @at, @code, 'category', @eid, @meta);
            """;
        cmd.Parameters.AddWithValue("@id", LedgerVault.Domain.Primitives.EntityId.New());
        cmd.Parameters.AddWithValue("@at", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("@code", eventCode);
        cmd.Parameters.AddWithValue("@eid", categoryId);
        cmd.Parameters.AddWithValue("@meta", (object?)metadataJson ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
