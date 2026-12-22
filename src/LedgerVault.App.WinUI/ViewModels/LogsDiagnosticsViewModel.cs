using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.App.WinUI.Controls.Shared;
using LedgerVault.Application.Interfaces;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed partial class LogsDiagnosticsViewModel(
    IAppPaths appPaths,
    ICorrelationContext correlationContext,
    IDatabaseBootstrapper bootstrapper,
    IVaultService vaultService) : ObservableObject
{
    private const int MaxLoadedLines = 2000;
    private List<string> _allLoadedLines = [];
    private List<string> _filteredLines = [];

    public ObservableCollection<string> RecentLogLines { get; } = [];

    [ObservableProperty] public partial string LogsDirectory { get; set; } = string.Empty;
    [ObservableProperty] public partial string ActiveCorrelationId { get; set; } = string.Empty;
    [ObservableProperty] public partial string WorkingSetText { get; set; } = string.Empty;
    [ObservableProperty] public partial string IntegrityStatus { get; set; } = "—";
    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string LevelFilter { get; set; } = "ALL";
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial int CurrentPage { get; set; } = 1;
    [ObservableProperty] public partial int PageSize { get; set; } = 20;
    [ObservableProperty] public partial int TotalFilteredCount { get; set; }
    [ObservableProperty] public partial string? SelectedLogLine { get; set; }

    partial void OnSearchQueryChanged(string value)
    {
        CurrentPage = 1;
        ApplyFilter();
    }

    partial void OnLevelFilterChanged(string value)
    {
        CurrentPage = 1;
        ApplyFilter();
    }

    public void SetPage(int page)
    {
        CurrentPage = Math.Max(1, page);
        UpdatePageSlice();
    }

    public void SetPageSize(int pageSize)
    {
        PageSize = Math.Max(1, pageSize);
        CurrentPage = 1;
        UpdatePageSlice();
    }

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

            _allLoadedLines = await Task.Run(() => ReadLatestLines(appPaths.LogsDirectory, MaxLoadedLines), ct);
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

    public string GetExportText() =>
        _filteredLines.Count == 0
            ? string.Empty
            : string.Join(Environment.NewLine, _filteredLines);

    public async Task<int> ExportLogsToFileAsync(string filePath, CancellationToken ct = default)
    {
        var lines = _filteredLines.ToList();
        var content = string.Join(Environment.NewLine, lines);
        await File.WriteAllTextAsync(filePath, content, System.Text.Encoding.UTF8, ct);
        return lines.Count;
    }

    public async Task<(int Deleted, int Truncated)> ClearLogsAsync(CancellationToken ct = default)
    {
        var result = await Task.Run(() => ClearLogFiles(appPaths.LogsDirectory), ct);
        _allLoadedLines.Clear();
        _filteredLines.Clear();
        RecentLogLines.Clear();
        SelectedLogLine = null;
        TotalFilteredCount = 0;
        CurrentPage = 1;
        IsEmpty = true;
        return result;
    }

    private void ApplyFilter()
    {
        var q = SearchQuery.Trim();
        var level = LevelFilter;

        _filteredLines = _allLoadedLines.Where(line =>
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

        TotalFilteredCount = _filteredLines.Count;
        UpdatePageSlice();
    }

    private void UpdatePageSlice()
    {
        var pageItems = PaginationBar.Slice(_filteredLines, CurrentPage, PageSize, out var clampedPage, out _);
        CurrentPage = clampedPage;

        RecentLogLines.Clear();
        foreach (var line in pageItems)
        {
            RecentLogLines.Add(line);
        }

        IsEmpty = _filteredLines.Count == 0;
    }

    private static List<string> ReadLatestLines(string directory, int maxLines)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var files = Directory.EnumerateFiles(directory, "ledgervault-*.log")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();

        if (files.Count == 0)
        {
            return [];
        }

        const long maxTailBytes = 512 * 1024;
        var collected = new List<string>();

        foreach (var file in files)
        {
            if (collected.Count >= maxLines)
            {
                break;
            }

            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (stream.Length == 0)
                {
                    continue;
                }

                if (stream.Length > maxTailBytes)
                {
                    stream.Seek(-maxTailBytes, SeekOrigin.End);
                }

                using var reader = new StreamReader(stream);
                if (stream.Position > 0)
                {
                    _ = reader.ReadLine();
                }

                var fileLines = new List<string>();
                while (reader.ReadLine() is { } line)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        fileLines.Add(line);
                    }
                }

                fileLines.Reverse();
                collected.AddRange(fileLines.Take(maxLines - collected.Count));
            }
            catch (IOException)
            {
                // Skip unreadable log file gracefully.
            }
        }

        return collected;
    }

    private static (int Deleted, int Truncated) ClearLogFiles(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return (0, 0);
        }

        var deleted = 0;
        var truncated = 0;

        foreach (var file in Directory.EnumerateFiles(directory, "ledgervault-*.log").ToList())
        {
            try
            {
                File.Delete(file);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Active log file may be held open by Serilog — truncate it in place.
                try
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                    stream.SetLength(0);
                    stream.Flush();
                    truncated++;
                }
                catch
                {
                    // Best-effort clear when file is strictly locked.
                }
            }
        }

        return (deleted, truncated);
    }
}
