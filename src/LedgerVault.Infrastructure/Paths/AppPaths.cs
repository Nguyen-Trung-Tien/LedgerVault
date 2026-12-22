using LedgerVault.Application.Interfaces;

namespace LedgerVault.Infrastructure.Paths;

public sealed class AppPaths : IAppPaths
{
    public AppPaths(string? customBaseDirectory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(customBaseDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LedgerVault")
            : Path.GetFullPath(customBaseDirectory);

        VaultsDirectory = Path.Combine(BaseDirectory, "vaults");
        ConfigDirectory = Path.Combine(BaseDirectory, "config");
        LogsDirectory = Path.Combine(BaseDirectory, "logs");
        TempDirectory = Path.Combine(BaseDirectory, "temp");
        SettingsFilePath = Path.Combine(ConfigDirectory, "settings.json");

        EnsureBaseDirectories();
    }

    public string BaseDirectory { get; }
    public string VaultsDirectory { get; }
    public string ConfigDirectory { get; }
    public string LogsDirectory { get; }
    public string TempDirectory { get; }
    public string SettingsFilePath { get; }

    public string GetVaultDirectory(string vaultId)
    {
        var safeVaultId = SanitizeVaultId(vaultId);
        return Path.Combine(VaultsDirectory, safeVaultId);
    }

    public string GetVaultDatabasePath(string vaultId) =>
        Path.Combine(GetVaultDirectory(vaultId), "ledger.db");

    public string GetVaultKeyPath(string vaultId) =>
        Path.Combine(GetVaultDirectory(vaultId), "vault.key.dpapi");

    public string GetVaultBackupsDirectory(string vaultId) =>
        Path.Combine(GetVaultDirectory(vaultId), "backups");

    private void EnsureBaseDirectories()
    {
        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(VaultsDirectory);
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(TempDirectory);
    }

    private static string SanitizeVaultId(string vaultId)
    {
        if (string.IsNullOrWhiteSpace(vaultId) ||
            vaultId.Contains("..", StringComparison.Ordinal) ||
            vaultId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Invalid vault identifier.", nameof(vaultId));
        }

        return vaultId.Trim();
    }
}
