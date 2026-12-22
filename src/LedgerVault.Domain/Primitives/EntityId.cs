namespace LedgerVault.Domain.Primitives;

public static class EntityId
{
    public static string New() => Guid.CreateVersion7().ToString("D");
}
