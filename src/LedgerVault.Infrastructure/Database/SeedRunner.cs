using System.Reflection;
using System.Text;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Application.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Database;

public sealed class SeedRunner(
    ISqliteConnectionFactory connectionFactory,
    ILogger<SeedRunner> logger) : ISeedRunner
{
    private const string ResourcePrefix = "LedgerVault.Infrastructure.Seeds.";

    public async Task<Result<SeedResult>> RunSeedAsync(string vaultId, CancellationToken ct = default)
    {
        await connectionFactory.WriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connResult = await connectionFactory.OpenVaultConnectionAsync(vaultId, ct).ConfigureAwait(false);
            if (!connResult.IsSuccess || connResult.Value is null)
            {
                return Result<SeedResult>.Fail(
                    connResult.Error ?? new AppError(ErrorCodes.InternalUnexpected, ErrorI18nKeys.InternalUnexpected));
            }

            await using var connection = connResult.Value;
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            try
            {
                foreach (var sql in LoadEmbeddedSeeds())
                {
                    await using var cmd = connection.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = sql;
                    await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await tx.CommitAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync(ct).ConfigureAwait(false);
                logger.LogError(ex, "Seed execution failed for vault {VaultId}.", vaultId);
                return Result<SeedResult>.Fail(ErrorCodes.DbConstraintViolation, ErrorI18nKeys.DbConstraintViolation);
            }

            var vaultCount = await CountAsync(connection, "vault_metadata", ct).ConfigureAwait(false);
            var catCount = await CountAsync(connection, "categories", ct).ConfigureAwait(false);
            var scnCount = await CountAsync(connection, "forecast_scenarios", ct).ConfigureAwait(false);

            logger.LogInformation(
                "Idempotent seed completed for vault {VaultId}: vaults={Vaults}, categories={Categories}, scenarios={Scenarios}.",
                vaultId, vaultCount, catCount, scnCount);

            return Result<SeedResult>.Ok(new SeedResult(vaultCount, catCount, scnCount));
        }
        finally
        {
            connectionFactory.WriteGate.Release();
        }
    }

    private static async Task<int> CountAsync(SqliteConnection connection, string allowedTable, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = allowedTable switch
        {
            "vault_metadata" => "SELECT COUNT(*) FROM vault_metadata;",
            "categories" => "SELECT COUNT(*) FROM categories;",
            "forecast_scenarios" => "SELECT COUNT(*) FROM forecast_scenarios;",
            _ => throw new ArgumentOutOfRangeException(nameof(allowedTable))
        };
        var raw = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(raw);
    }

    private static List<string> LoadEmbeddedSeeds()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var scripts = new List<string>();

        foreach (var resourceName in assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded seed resource: {resourceName}");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            scripts.Add(reader.ReadToEnd());
        }

        return scripts;
    }
}
