using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerVault.Application.Interfaces;

namespace LedgerVault.App.WinUI.ViewModels;

public sealed partial class LogsDiagnosticsViewModel(
    IAppPaths appPaths,
    ICorrelationContext correlationContext) : ObservableObject
{
    public ObservableCollection<string> RecentLogLines { get; } = [];

    [ObservableProperty]
    public partial string LogsDirectory { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ActiveCorrelationId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WorkingSetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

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

            var lines = await Task.Run(() => ReadLatestLines(appPaths.LogsDirectory, 80), ct);
            RecentLogLines.Clear();
            foreach (var line in lines)
            {
                RecentLogLines.Add(line);
            }
        }
        finally
        {
            IsLoading = false;
        }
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

        using var stream = new FileStream(latestFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var all = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            all.Add(line);
        }

        return all.TakeLast(maxLines).Reverse().ToList();
    }
}
