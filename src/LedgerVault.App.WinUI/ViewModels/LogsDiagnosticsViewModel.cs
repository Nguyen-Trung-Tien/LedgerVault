using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.Application.Interfaces;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed partial class LogsDiagnosticsViewModel(
    IAppPaths appPaths,
    ICorrelationContext correlationContext,
    IDatabaseBootstrapper bootstrapper,
    IVaultService vaultService) : ObservableObject
{
    private List<string> _allLoadedLines = [];

    public ObservableCollection<string> RecentLogLines { get; } = [];

    [ObservableProperty] public partial string LogsDirectory { get; set; } = string.Empty;
    [ObservableProperty] public partial string ActiveCorrelationId { get; set; } = string.Empty;
    [ObservableProperty] public partial string WorkingSetText { get; set; } = string.Empty;
    [ObservableProperty] public partial string IntegrityStatus { get; set; } = "—";
    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string LevelFilter { get; set; } = "ALL";
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();
    partial void OnLevelFilterChanged(string value) => ApplyFilter();

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        IsLoading = true;
        try
        {
            LogsDirectory = appPaths.LogsDirectory;
            ActiveCorrelationId = correlationContext.CorrelationId;

            var workingSetMb = Environment.WorkingSet / (1024m * 1024m);
            WorkingSetText = $"{workingSetMb:N1} MB";

            _allLoadedLines = await Task.Run(() => ReadLatestLines(appPaths.LogsDirectory, 200), ct);
            ApplyFilter();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task RunIntegrityCheckAsync(CancellationToken ct = default)
    {
        var vaultId = string.IsNullOrWhiteSpace(vaultService.ActiveVaultId) ? "default" : vaultService.ActiveVaultId;
        var res = await bootstrapper.RunIntegrityCheckAsync(vaultId, ct);
        IntegrityStatus = res.IsSuccess ? (res.Value ?? "ok") : (res.Error?.Code ?? "FAILED");
    }

    private void ApplyFilter()
    {
        var q = SearchQuery.Trim();
        var level = LevelFilter;

        var filtered = _allLoadedLines.Where(line =>
        {
            if (!string.Equals(level, "ALL", StringComparison.OrdinalIgnoreCase)
                && !line.Contains($"[{level}]", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(q) && !line.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }).ToList();

        RecentLogLines.Clear();
        foreach (var line in filtered)
        {
            RecentLogLines.Add(line);
        }

        IsEmpty = RecentLogLines.Count == 0;
    }

    private static List<string> ReadLatestLines(string directory, int maxLines)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var latestFile = Directory.EnumerateFiles(directory, "ledgervault-*.log")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();

        if (latestFile is null)
        {
            return [];
        }

        const long maxTailBytes = 128 * 1024;
        using var stream = new FileStream(latestFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (stream.Length > maxTailBytes)
        {
            stream.Seek(-maxTailBytes, SeekOrigin.End);
        }

        using var reader = new StreamReader(stream);
        if (stream.Position > 0)
        {
            _ = reader.ReadLine();
        }

        var all = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            all.Add(line);
        }

        return all.TakeLast(maxLines).Reverse().ToList();
    }
}
