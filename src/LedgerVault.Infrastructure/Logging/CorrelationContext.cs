using LedgerVault.Application.Interfaces;

namespace LedgerVault.Infrastructure.Logging;

public sealed class CorrelationContext : ICorrelationContext
{
    private static readonly AsyncLocal<string?> CurrentId = new();

    public CorrelationContext()
    {
        SessionCorrelationId = Guid.CreateVersion7().ToString("N")[..16];
    }

    public string SessionCorrelationId { get; }

    public string CorrelationId => CurrentId.Value ?? SessionCorrelationId;

    public IDisposable BeginScope(string correlationId)
    {
        var previous = CurrentId.Value;
        CurrentId.Value = string.IsNullOrWhiteSpace(correlationId) ? SessionCorrelationId : correlationId;
        return new ScopeHandle(previous);
    }

    private sealed class ScopeHandle(string? previous) : IDisposable
    {
        public void Dispose() => CurrentId.Value = previous;
    }
}
