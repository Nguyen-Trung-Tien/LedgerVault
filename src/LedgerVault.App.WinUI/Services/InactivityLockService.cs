using LedgerVault.Application.Interfaces;
using Microsoft.UI.Dispatching;

namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Monitors user pointer/keyboard activity and raises LockRequested after configured idle timeout.
/// </summary>
public sealed class InactivityLockService(ISettingsService settingsService) : IDisposable
{
    private DispatcherQueueTimer? _timer;
    private DateTimeOffset _lastActivityUtc = DateTimeOffset.UtcNow;
    private bool _disposed;

    public event EventHandler? LockRequested;

    public void Start(DispatcherQueue dispatcherQueue)
    {
        Stop();
        _lastActivityUtc = DateTimeOffset.UtcNow;
        _timer = dispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(15);
        _timer.IsRepeating = true;
        _timer.Tick += OnTick;
        _timer.Start();
    }

    public void RecordActivity()
    {
        _lastActivityUtc = DateTimeOffset.UtcNow;
    }

    public void Stop()
    {
        if (_timer is not null)
        {
            _timer.Tick -= OnTick;
            _timer.Stop();
            _timer = null;
        }
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
    {
        var timeoutMinutes = settingsService.Current.AutoLockMinutes;
        if (timeoutMinutes <= 0)
        {
            return;
        }

        if (DateTimeOffset.UtcNow - _lastActivityUtc >= TimeSpan.FromMinutes(timeoutMinutes))
        {
            _lastActivityUtc = DateTimeOffset.UtcNow;
            LockRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            Stop();
            _disposed = true;
        }
    }
}
