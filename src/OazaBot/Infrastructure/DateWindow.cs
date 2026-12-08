namespace OazaBot.Infrastructure;

// A single Discord select with two-week windows; navigation crosses month/year boundaries.
public static class DateWindow
{
    public const int Size = 14;
    public static DateOnly[] Forward(DateOnly start, DateOnly min, DateOnly max)
    {
        start = start < min ? min : start > max ? max : start;
        return Enumerable.Range(0, Math.Min(Size, max.DayNumber - start.DayNumber + 1)).Select(start.AddDays).ToArray();
    }
    public static DateOnly[] Backward(DateOnly end, DateOnly min, DateOnly max)
    {
        end = end < min ? min : end > max ? max : end;
        var count = Math.Min(Size, end.DayNumber - min.DayNumber + 1);
        return Enumerable.Range(0, count).Select(i => end.AddDays(i - count + 1)).ToArray();
    }
}
