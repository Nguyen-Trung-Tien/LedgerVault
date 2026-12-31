using System.Text.Json;
using System.Text.Json.Serialization;
using LedgerVault.Application.Common;
using LedgerVault.Application.Config;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Config;

public sealed class SettingsStore(
    IAppPaths appPaths,
    ILogger<SettingsStore> logger) : ISettingsService, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        PropertyNameCaseInsensitive = true
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings _current = AppSettings.CreateDefault();

    public void Dispose() => _gate.Dispose();

    public AppSettings Current
    {
        get => Volatile.Read(ref _current);
        private set => Volatile.Write(ref _current, value);
    }
    public bool WasRecoveredFromCorruption { get; private set; }

    public async Task<Result<AppSettings>> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(appPaths.ConfigDirectory);
            var path = appPaths.SettingsFilePath;

            if (!File.Exists(path))
            {
                var defaults = AppSettings.CreateDefault();
                await WriteAtomicAsync(path, defaults, ct).ConfigureAwait(false);
                Current = defaults;
                WasRecoveredFromCorruption = false;
                logger.LogInformation("Created default settings file at {Path}.", path);
                return Result<AppSettings>.Ok(defaults);
            }

            try
            {
                var raw = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
                var parsed = JsonSerializer.Deserialize<AppSettings>(raw, JsonOptions);
                if (parsed is not null && parsed.IsValid(out _))
                {
                    Current = parsed;
                    WasRecoveredFromCorruption = false;
                    return Result<AppSettings>.Ok(parsed);
                }

                var invalidReason = parsed is null ? "Deserialized null." : (parsed.IsValid(out var r) ? "Unknown" : r);
                logger.LogWarning("Invalid settings schema detected ({Reason}). Backing up and restoring defaults.", invalidReason);
            }
            catch (JsonException ex)
            {
                logger.LogWarning(ex, "Corrupt settings JSON detected. Backing up and restoring defaults.");
            }

            await BackupCorruptFileAndRestoreDefaultsAsync(path, ct).ConfigureAwait(false);
            return Result<AppSettings>.Ok(Current);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogError(ex, "Permission denied accessing settings file.");
            return Result<AppSettings>.Fail(ErrorCodes.OsPermDenied, ErrorI18nKeys.OsPermDenied);
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "IO failure accessing settings file.");
            return Result<AppSettings>.Fail(ErrorCodes.IoFileLocked, ErrorI18nKeys.IoFileLocked, isRetryable: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result<Unit>> SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        if (!settings.IsValid(out var reason))
        {
            logger.LogWarning("Rejected saving invalid settings: {Reason}.", reason);
            return Result<Unit>.Fail(ErrorCodes.ValidationRequired, ErrorI18nKeys.ValidationRequired);
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(appPaths.ConfigDirectory);
            await WriteAtomicAsync(appPaths.SettingsFilePath, settings, ct).ConfigureAwait(false);
            Current = settings;
            return Result<Unit>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogError(ex, "Permission denied saving settings file.");
            return Result<Unit>.Fail(ErrorCodes.OsPermDenied, ErrorI18nKeys.OsPermDenied);
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "IO failure saving settings file.");
            return Result<Unit>.Fail(ErrorCodes.IoFileLocked, ErrorI18nKeys.IoFileLocked, isRetryable: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task BackupCorruptFileAndRestoreDefaultsAsync(string path, CancellationToken ct)
    {
        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
        var backupPath = Path.Combine(appPaths.ConfigDirectory, $"settings.corrupt.{stamp}.json");
        var counter = 1;
        while (File.Exists(backupPath))
        {
            backupPath = Path.Combine(appPaths.ConfigDirectory, $"settings.corrupt.{stamp}.{counter++}.json");
        }

        File.Move(path, backupPath);
        logger.LogWarning("Moved corrupt settings file to {BackupPath}.", backupPath);

        var defaults = AppSettings.CreateDefault();
        await WriteAtomicAsync(path, defaults, ct).ConfigureAwait(false);
        Current = defaults;
        WasRecoveredFromCorruption = true;
    }

    private static async Task WriteAtomicAsync(string path, AppSettings settings, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        var tmpPath = path + ".tmp";
        await File.WriteAllTextAsync(tmpPath, json, ct).ConfigureAwait(false);
        if (File.Exists(path))
        {
            File.Replace(tmpPath, path, destinationBackupFileName: null);
        }
        else
        {
            File.Move(tmpPath, path);
        }
    }
}
