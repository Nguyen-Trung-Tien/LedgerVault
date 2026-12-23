using LedgerVault.Application.Common;
using Xunit;

namespace LedgerVault.Tests.Unit;

public sealed class PaginationTests
{
    [Fact]
    public void Slice_EmptySource_ReturnsEmptyAndSinglePage()
    {
        var result = PaginationHelper.Slice<int>([], currentPage: 3, pageSize: 10, out var clampedPage, out var totalPages);

        Assert.Empty(result);
        Assert.Equal(1, clampedPage);
        Assert.Equal(1, totalPages);
    }

    [Fact]
    public void Slice_SingleItem_ReturnsItemOnPageOne()
    {
        var result = PaginationHelper.Slice(["only"], currentPage: 1, pageSize: 10, out var clampedPage, out var totalPages);

        Assert.Equal(["only"], result);
        Assert.Equal(1, clampedPage);
        Assert.Equal(1, totalPages);
    }

    [Fact]
    public void Slice_TwentyFiveItems_PageSizeTen_ReturnsCorrectPages()
    {
        var items = Enumerable.Range(1, 25).ToList();

        var p1 = PaginationHelper.Slice(items, 1, 10, out var c1, out var total1);
        var p2 = PaginationHelper.Slice(items, 2, 10, out var c2, out var total2);
        var p3 = PaginationHelper.Slice(items, 3, 10, out var c3, out var total3);

        Assert.Equal(3, total1);
        Assert.Equal(1, c1);
        Assert.Equal(Enumerable.Range(1, 10), p1);

        Assert.Equal(3, total2);
        Assert.Equal(2, c2);
        Assert.Equal(Enumerable.Range(11, 10), p2);

        Assert.Equal(3, total3);
        Assert.Equal(3, c3);
        Assert.Equal(Enumerable.Range(21, 5), p3);
    }

    [Fact]
    public void Slice_OutOfRangePages_AreClampedSafely()
    {
        var items = Enumerable.Range(1, 15).ToList();

        var low = PaginationHelper.Slice(items, currentPage: -5, pageSize: 10, out var clampedLow, out var totalLow);
        var high = PaginationHelper.Slice(items, currentPage: 99, pageSize: 10, out var clampedHigh, out var totalHigh);

        Assert.Equal(2, totalLow);
        Assert.Equal(1, clampedLow);
        Assert.Equal(10, low.Count);

        Assert.Equal(2, totalHigh);
        Assert.Equal(2, clampedHigh);
        Assert.Equal([11, 12, 13, 14, 15], high);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void CalculateTotalPages_NonPositivePageSize_FallsBackToOne(int invalidSize)
    {
        Assert.Equal(5, PaginationHelper.CalculateTotalPages(5, invalidSize));
        Assert.Equal(1, PaginationHelper.CalculateTotalPages(0, invalidSize));
    }
}
