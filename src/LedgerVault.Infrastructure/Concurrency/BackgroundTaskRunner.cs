using System.Collections.Concurrent;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace LedgerVault.Infrastructure.Concurrency;

/// <summary>
/// Runs heavy work (CSV import, forecast simulation, backup encryption) off the UI thread
/// with bounded concurrency, progress reporting, mid-flight cancellation, and deterministic cleanup.
/// </summary>
public sealed class BackgroundTaskRunner : IBackgroundTaskRunner, IDisposable
{
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeTasks = new(StringComparer.Ordinal);
    private readonly ILogger<BackgroundTaskRunner> _logger;
    private int _disposed;

    public BackgroundTaskRunner(
        ILogger<BackgroundTaskRunner> logger,
        int maxConcurrency = 4)
    {
        _logger = logger;
        var bounded = Math.Clamp(maxConcurrency, 1, 16);
        _concurrencyGate = new SemaphoreSlim(bounded, bounded);
    }

    public int ActiveTaskCount => _activeTasks.Count;

    public async Task<Result<T>> RunAsync<T>(
        string taskId,
        Func<IProgress<TaskProgress>, CancellationToken, Task<Result<T>>> work,
        IProgress<TaskProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return ErrorCatalog.Fail<T>(ErrorCodes.InternalUnexpected);
        }

        if (string.IsNullOrWhiteSpace(taskId))
        {
            return ErrorCatalog.FailField<T>(ErrorCodes.ValidationRequired, "taskId");
        }

        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (!_activeTasks.TryAdd(taskId, linkedCts))
        {
            linkedCts.Dispose();
            return ErrorCatalog.FailField<T>(ErrorCodes.ConflictDuplicateName, "taskId");
        }

        var acquired = false;
        try
        {
            await _concurrencyGate.WaitAsync(linkedCts.Token).ConfigureAwait(false);
            acquired = true;

            var reporter = progress ?? NullProgress.Instance;
            return await Task.Run(() => work(reporter, linkedCts.Token), linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Background task {TaskId} was cancelled cleanly.", taskId);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled failure in background task {TaskId}.", taskId);
            return ErrorCatalog.Fail<T>(
                ErrorCodes.InternalUnexpected,
                new Dictionary<string, string> { ["taskId"] = taskId });
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _concurrencyGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Runner was disposed while this task was finishing.
                }
            }

            if (_activeTasks.TryRemove(taskId, out var removed))
            {
                try
                {
                    removed.Dispose();
                }
                catch (ObjectDisposedException)
                {
                    // Already disposed by Dispose().
                }
            }
        }
    }

    public bool Cancel(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return false;
        }

        if (_activeTasks.TryGetValue(taskId, out var cts))
        {
            try
            {
                cts.Cancel();
                return true;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        return false;
    }

    public void CancelAll()
    {
        foreach (var entry in _activeTasks)
        {
            try
            {
                entry.Value.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already cleaned up by RunAsync finally block.
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        CancelAll();
        foreach (var entry in _activeTasks)
        {
            if (_activeTasks.TryRemove(entry.Key, out var cts))
            {
                cts.Dispose();
            }
        }

        _concurrencyGate.Dispose();
    }

    private sealed class NullProgress : IProgress<TaskProgress>
    {
        public static readonly NullProgress Instance = new();
        public void Report(TaskProgress value) { }
    }
}
