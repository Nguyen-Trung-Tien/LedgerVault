namespace LedgerVault.Application.Common;

/// <summary>
/// Pure, UI-independent pagination helper shared by WinUI PaginationBar and ViewModels.
/// </summary>
public static class PaginationHelper
{
    public static int CalculateTotalPages(int totalItems, int pageSize)
    {
        var safeSize = Math.Max(1, pageSize);
        return totalItems <= 0 ? 1 : (int)Math.Ceiling(totalItems / (double)safeSize);
    }

    public static IReadOnlyList<T> Slice<T>(
        IReadOnlyList<T> source,
        int currentPage,
        int pageSize,
        out int clampedPage,
        out int totalPages)
    {
        var safeSize = Math.Max(1, pageSize);
        totalPages = CalculateTotalPages(source.Count, safeSize);
        clampedPage = Math.Clamp(currentPage, 1, totalPages);
        if (source.Count == 0)
        {
            return [];
        }

        var skip = (clampedPage - 1) * safeSize;
        return source.Skip(skip).Take(safeSize).ToList();
    }
}
