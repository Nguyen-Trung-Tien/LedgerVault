using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Paths;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"lv_settings_{Guid.NewGuid():N}");

    [Fact]
    public async Task LoadAsync_CreatesDefaults_AndRecoversFromCorruptJson()
    {
        var paths = new AppPaths(_tempRoot);
        var store = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);

        var firstLoad = await store.LoadAsync();
        Assert.True(firstLoad.IsSuccess);
        Assert.Equal(1, firstLoad.Value?.SchemaVersion);
        Assert.False(store.WasRecoveredFromCorruption);

        // Corrupt the JSON file deliberately
        await File.WriteAllTextAsync(paths.SettingsFilePath, "{ corrupt-json !!!");

        var recovered = await store.LoadAsync();
        Assert.True(recovered.IsSuccess);
        Assert.True(store.WasRecoveredFromCorruption);
        Assert.Equal("vi", recovered.Value?.Language);

        var backups = Directory.GetFiles(paths.ConfigDirectory, "settings.corrupt.*.json");
        Assert.Single(backups);
    }

    [Fact]
    public async Task LoadAsync_RecoversFromInvalidSchemaVersion()
    {
        var paths = new AppPaths(_tempRoot);
        var store = new SettingsStore(paths, NullLogger<SettingsStore>.Instance);
        await File.WriteAllTextAsync(paths.SettingsFilePath, """{ "schemaVersion": 999, "language": "vi", "themeMode": "System" }""");

        var recovered = await store.LoadAsync();
        Assert.True(recovered.IsSuccess);
        Assert.True(store.WasRecoveredFromCorruption);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
