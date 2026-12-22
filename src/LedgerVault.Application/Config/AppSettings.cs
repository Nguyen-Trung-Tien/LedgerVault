namespace LedgerVault.Application.Config;

public sealed record WindowSettings
{
    public int X { get; init; } = 120;
    public int Y { get; init; } = 80;
    public int Width { get; init; } = 1360;
    public int Height { get; init; } = 840;
    public bool IsMaximized { get; init; }
}

public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string Language { get; init; } = "vi";
    public string ThemeMode { get; init; } = "System";
    public string? LastVaultId { get; init; }
    public int AutoLockMinutes { get; init; } = 5;
    public WindowSettings Window { get; init; } = new();
    public bool PrivacyMaskEnabled { get; init; }
    public bool AskVaultOnStartup { get; init; }
    public string? LastBackupReminderUtc { get; init; }

    public static AppSettings CreateDefault() => new();

    public bool IsValid(out string? reason)
    {
        if (SchemaVersion != CurrentSchemaVersion)
        {
            reason = $"Unsupported schemaVersion: {SchemaVersion}";
            return false;
        }

        if (Language is not ("vi" or "en"))
        {
            reason = $"Unsupported language: {Language}";
            return false;
        }

        if (ThemeMode is not ("System" or "Light" or "Dark"))
        {
            reason = $"Unsupported themeMode: {ThemeMode}";
            return false;
        }

        if (AutoLockMinutes is < 0 or > 120)
        {
            reason = $"Invalid autoLockMinutes: {AutoLockMinutes}";
            return false;
        }

        if (Window is null || Window.Width < 640 || Window.Height < 560)
        {
            reason = "Window dimensions must be at least 640x560.";
            return false;
        }

        reason = null;
        return true;
    }
}
