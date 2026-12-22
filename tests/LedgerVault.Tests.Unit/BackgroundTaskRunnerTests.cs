using System.Collections.Concurrent;
using LedgerVault.Application.Common;
using LedgerVault.Application.Interfaces;
using LedgerVault.Infrastructure.Concurrency;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class BackgroundTaskRunnerTests
{
    [Fact]
    public async Task RunAsync_ReportsProgress_AndCleansUpActiveTasks()
    {
        using var runner = new BackgroundTaskRunner(NullLogger<BackgroundTaskRunner>.Instance, maxConcurrency: 2);
        var reports = new ConcurrentQueue<TaskProgress>();
        var progress = new Progress<TaskProgress>(p => reports.Enqueue(p));

        var result = await runner.RunAsync(
            "import-1",
            async (prog, ct) =>
            {
                for (var i = 1; i <= 5; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    prog.Report(new TaskProgress("import-1", "importing", i, 5, i * 20));
                    await Task.Delay(5, ct);
                }

                return Result<int>.Ok(5);
            },
            progress);

        Assert.True(result.IsSuccess);
        Assert.Equal(5, result.Value);
        Assert.Equal(0, runner.ActiveTaskCount);
    }

    [Fact]
    public async Task RunAsync_EnforcesBoundedConcurrency()
    {
        using var runner = new BackgroundTaskRunner(NullLogger<BackgroundTaskRunner>.Instance, maxConcurrency: 2);
        var current = 0;
        var maxObserved = 0;

        var tasks = Enumerable.Range(0, 8)
            .Select(i => runner.RunAsync<int>(
                $"job-{i}",
                async (_, ct) =>
                {
                    var now = Interlocked.Increment(ref current);
                    int snapshot;
                    do
                    {
                        snapshot = Volatile.Read(ref maxObserved);
                        if (now <= snapshot)
                        {
                            break;
                        }
                    } while (Interlocked.CompareExchange(ref maxObserved, now, snapshot) != snapshot);

                    await Task.Delay(40, ct);
                    Interlocked.Decrement(ref current);
                    return Result<int>.Ok(i);
                }))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.True(r.IsSuccess));
        Assert.InRange(maxObserved, 1, 2);
        Assert.Equal(0, runner.ActiveTaskCount);
    }

    [Fact]
    public async Task Cancel_MidFlightTask_ThrowsCancellation_AndLeaksNothing()
    {
        using var runner = new BackgroundTaskRunner(NullLogger<BackgroundTaskRunner>.Instance, maxConcurrency: 2);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = false;

        var runningTask = runner.RunAsync<LedgerVault.Application.Common.Unit>(
            "long-job",
            async (_, ct) =>
            {
                using var resource = new DisposableProbe(() => disposed = true);
                started.SetResult();
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                return Result<LedgerVault.Application.Common.Unit>.Ok(LedgerVault.Application.Common.Unit.Value);
            });

        await started.Task;
        Assert.Equal(1, runner.ActiveTaskCount);
        Assert.True(runner.Cancel("long-job"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runningTask);
        Assert.True(disposed);
        Assert.Equal(0, runner.ActiveTaskCount);
    }

    [Fact]
    public async Task RunAsync_ConvertsUnexpectedException_ToTypedErrorCode()
    {
        using var runner = new BackgroundTaskRunner(NullLogger<BackgroundTaskRunner>.Instance, maxConcurrency: 2);

        var result = await runner.RunAsync<int>(
            "boom-job",
            (_, _) => throw new InvalidOperationException("internal details must not leak"));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCodes.InternalUnexpected, result.Error?.Code);
        Assert.Equal(ErrorI18nKeys.InternalUnexpected, result.Error?.I18nKey);
        Assert.Equal(0, runner.ActiveTaskCount);
    }

    private sealed class DisposableProbe(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
