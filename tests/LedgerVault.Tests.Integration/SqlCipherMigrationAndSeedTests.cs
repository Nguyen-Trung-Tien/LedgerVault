using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Integration;

public sealed class SqlCipherMigrationAndSeedTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_int_{Guid.NewGuid():N}");

    [Fact]
    public async Task Bootstrap_EncryptsWithSqlCipher_EnablesWal_AndSeedsIdempotentlyTwice()
    {
        var paths = new AppPaths(_tempRoot);
        var keyStore = new DpapiKeyStore(paths, NullLogger<DpapiKeyStore>.Instance);
        var settings = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        var correlation = new CorrelationContext();
        using var factory = new SqliteConnectionFactory(paths, keyStore, NullLogger<SqliteConnectionFactory>.Instance);
        var migrationRunner = new MigrationRunner(factory, paths, NullLogger<MigrationRunner>.Instance);
        var seedRunner = new SeedRunner(factory, NullLogger<SeedRunner>.Instance);
        var auditLog = new AuditLogService(factory, NullLogger<AuditLogService>.Instance);
        var bootstrapper = new DatabaseBootstrapper(
            paths, settings, correlation, factory, migrationRunner, seedRunner, auditLog, NullLogger<DatabaseBootstrapper>.Instance);

        const string vaultId = "test-vault";

        // 1. First bootstrap (migrate + seed #1)
        var bootResult = await bootstrapper.BootstrapAsync(vaultId);
        Assert.True(bootResult.IsSuccess);
        Assert.NotNull(bootResult.Value);
        Assert.True(bootResult.Value.IsSqlCipherEncrypted);
        Assert.Equal("wal", bootResult.Value.JournalMode, ignoreCase: true);
        Assert.Equal(4, bootResult.Value.SchemaVersion);
        Assert.Equal(4, bootResult.Value.AppliedMigrationsCount);

        // 2. Double-check SQLite header is NOT plaintext "SQLite format 3"
        Assert.True(DatabaseBootstrapper.IsDatabaseEncrypted(paths.GetVaultDatabasePath(vaultId)));

        // 3. Run seed #2 explicitly and verify identical row counts (idempotent)
        var seed1 = await seedRunner.RunSeedAsync(vaultId);
        var seed2 = await seedRunner.RunSeedAsync(vaultId);
        Assert.True(seed1.IsSuccess);
        Assert.True(seed2.IsSuccess);
        Assert.Equal(seed1.Value, seed2.Value);
        Assert.Equal(15, seed2.Value!.CategoriesCount);
        Assert.Equal(1, seed2.Value.ScenariosCount);
        Assert.Equal(1, seed2.Value.VaultCount);

        // 4. Verify integrity check passes
        var integrity = await bootstrapper.RunIntegrityCheckAsync(vaultId);
        Assert.True(integrity.IsSuccess);
        Assert.Equal("ok", integrity.Value, ignoreCase: true);

        // 5. Verify audit_logs append-only triggers reject UPDATE and DELETE
        var connResult = await factory.OpenVaultConnectionAsync(vaultId);
        Assert.True(connResult.IsSuccess);
        await using var conn = connResult.Value!;

        await using (var updateCmd = conn.CreateCommand())
        {
            updateCmd.CommandText = "UPDATE audit_logs SET event_code = 'TAMPERED';";
            await Assert.ThrowsAsync<SqliteException>(() => updateCmd.ExecuteNonQueryAsync());
        }

        await using (var deleteCmd = conn.CreateCommand())
        {
            deleteCmd.CommandText = "DELETE FROM audit_logs;";
            await Assert.ThrowsAsync<SqliteException>(() => deleteCmd.ExecuteNonQueryAsync());
        }

        // 6. Verify all required tables exist
        var expectedTables = new[]
        {
            "vault_metadata", "accounts", "categories", "journal_entries", "journal_lines",
            "budget_envelopes", "debt_profiles", "asset_valuations", "recurring_rules", "auto_rules",
            "import_templates", "import_batches", "receipts", "forecast_scenarios", "scenario_items",
            "audit_logs", "schema_migrations", "savings_profiles", "exchange_rates"
        };

        await using var tableCmd = conn.CreateCommand();
        tableCmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
        var actualTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var reader = await tableCmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                actualTables.Add(reader.GetString(0));
            }
        }

        foreach (var table in expectedTables)
        {
            Assert.Contains(table, actualTables);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
