using OazaBot.Infrastructure;
using Xunit;

public sealed class DateWindowTests
{
    [Fact]
    public void FutureWindowsCrossYearWithoutGaps()
    {
        var min = new DateOnly(2026, 12, 4);
        var max = min.AddYears(1);
        var first = DateWindow.Forward(min, min, max);
        var second = DateWindow.Forward(first[^1].AddDays(1), min, max);
        var third = DateWindow.Forward(second[^1].AddDays(1), min, max);
        Assert.Equal(14, first.Length);
        Assert.Equal(first[^1].AddDays(1), second[0]);
        Assert.Contains(new DateOnly(2027, 1, 1), third);
        Assert.Equal(max, Assert.Single(DateWindow.Forward(max, min, max)));
    }
    [Fact]
    public void PastWindowsNeverIncludeFuture()
    {
        var min = new DateOnly(1900, 1, 1);
        var now = new DateOnly(2026, 12, 4);
        var first = DateWindow.Backward(now.AddDays(20), min, now);
        var prev = DateWindow.Backward(first[0].AddDays(-1), min, now);
        Assert.Equal(14, first.Length);
        Assert.Equal(now, first[^1]);
        Assert.Equal(first[0].AddDays(-1), prev[^1]);
        Assert.Equal(min, Assert.Single(DateWindow.Backward(min, min, now)));
    }
}
