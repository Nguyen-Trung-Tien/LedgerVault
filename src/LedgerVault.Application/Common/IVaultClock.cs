using System.Globalization;

namespace LedgerVault.Application.Common;

/// <summary>
/// Clock abstraction separating user-local financial calendar dates (e.g., UTC+7)
/// from UTC timestamps used for audit logs and metadata.
/// </summary>
public interface IVaultClock
{
    DateOnly LocalToday { get; }
    string LocalMonthKey { get; }
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemVaultClock : IVaultClock
{
    public DateOnly LocalToday => DateOnly.FromDateTime(DateTime.Now);
    public string LocalMonthKey => DateTime.Now.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
