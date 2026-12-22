using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Domain.Entities;
using LedgerVault.Domain.Primitives;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class AuditLogService(
    ISqliteConnectionFactory connectionFactory,
    ILogger<AuditLogService> logger) : IAuditLogService
{
    public async Task<Result<Unit>> AppendAsync(
        string vaultId,
        string eventCode,
        string entityType,
        string? entityId = null,
        string? metadataJson = null,
        CancellationToken ct = default)
    {
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<Unit>.Fail(
                    connResult.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO audit_logs (id, occurred_at, event_code, entity_type, entity_id, metadata_json)
                VALUES (@id, @occurred_at, @event_code, @entity_type, @entity_id, @metadata_json);
                """;
            cmd.Parameters.AddWithValue("@id", EntityId.New());
            cmd.Parameters.AddWithValue("@occurred_at", DateTimeOffset.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("@event_code", eventCode);
            cmd.Parameters.AddWithValue("@entity_type", entityType);
            cmd.Parameters.AddWithValue("@entity_id", (object?)entityId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@metadata_json", (object?)metadataJson ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result<Unit>.Ok(Unit.Value);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "Failed to append audit log event {EventCode}.", eventCode);
            return Result<Unit>.Fail(ErrorCodes.DbConstraintViolation, ErrorI18nKeys.DbConstraintViolation);
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    public async Task<Result<IReadOnlyList<AuditLog>>> GetRecentAsync(
        string vaultId,
        int limit = 100,
        CancellationToken ct = default)
    {
        var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
        if (!connResult.IsSuccess || connResult.Value is null)
        {
            return Result<IReadOnlyList<AuditLog>>.Fail(
                connResult.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
        }

        await using var connection = connResult.Value;
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, occurred_at, event_code, entity_type, entity_id, metadata_json
            FROM audit_logs
            ORDER BY occurred_at DESC
            LIMIT @limit;
            """;
        cmd.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 500));

        var logs = new List<AuditLog>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            logs.Add(new AuditLog(
                Id: reader.GetString(0),
                OccurredAt: reader.GetString(1),
                EventCode: reader.GetString(2),
                EntityType: reader.GetString(3),
                EntityId: reader.IsDBNull(4) ? null : reader.GetString(4),
                MetadataJson: reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return Result<IReadOnlyList<AuditLog>>.Ok(logs);
    }
}
