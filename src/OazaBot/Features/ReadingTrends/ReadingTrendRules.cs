using System.Globalization;
using OazaBot.Infrastructure;

namespace OazaBot.Features.ReadingTrends;

public sealed record ReadingTrendBucket(string Kind, string Label, string? Author, long Readers, long Books);
public static class ReadingTrendRules
{
    public const int MinimumReaders = 5;
    public const int TopLimit = 10;
    public static bool Consented(ReaderProfile p) => p.ShareStats && p.ShareReadingTrends;
    public static HashSet<ulong> Owners(ClubOptions options, SocialData social, Func<ulong, bool> eligible)
        => options.ReadingTrends ? social.Profiles.Where(x => x.Key != 0 && Consented(x.Value) && eligible(x.Key)).Select(x => x.Key).ToHashSet() : new();
    public static (DateOnly Start, DateOnly End) Period(DateOnly today, string key)
        => key switch
        {
            "year" => (new(today.Year, 1, 1), new DateOnly(today.Year, today.Month, 1).AddDays(-1)),
            "lastyear" => (new(today.Year - 1, 1, 1), new(today.Year - 1, 12, 31)),
            _ => throw new ArgumentException("Nieznany okres.")
        };
    public static void ValidatePeriod(DateOnly start, DateOnly end)
    {
        if (start.Month != 1 || start.Day != 1 || end < start || end.Year != start.Year || end.Day != DateTime.DaysInMonth(end.Year, end.Month))
            throw new ArgumentException("Wybierz zakończone miesiące jednego roku.");
    }
    private static string Key(string value) => value.Trim().ToLowerInvariant();
    public static ReadingTrendBucket[] Build(IEnumerable<Book> books, HashSet<ulong> owners, DateOnly start, DateOnly end)
    {
        ValidatePeriod(start, end);
        if (owners.Count < MinimumReaders)
            return [];
        var selected = books.Where(b => owners.Contains(b.Owner) && SocialRules.FinishedIn(b, start, end)).ToArray();
        if (selected.Select(b => b.Owner).Distinct().Count() < MinimumReaders)
            return [];
        var months = selected.GroupBy(b => SocialRules.Date(b).ToString("yyyy-MM", CultureInfo.InvariantCulture))
            .Select(g => new ReadingTrendBucket("month", g.Key, null, g.Select(x => x.Owner).Distinct().LongCount(), g.LongCount()))
            .Where(x => x.Readers >= MinimumReaders).OrderBy(x => x.Label, StringComparer.Ordinal);
        var named = selected.Where(b => !string.IsNullOrWhiteSpace(b.Author)).ToArray();
        var titles = named.Where(b => !string.IsNullOrWhiteSpace(b.Title)).GroupBy(b => (Key(b.Title), Key(b.Author)))
            .Select(g => new ReadingTrendBucket("book", g.Key.Item1, g.Key.Item2, g.Select(x => x.Owner).Distinct().LongCount(), g.LongCount()));
        var authors = named.GroupBy(b => Key(b.Author))
            .Select(g => new ReadingTrendBucket("author", g.Key, null, g.Select(x => x.Owner).Distinct().LongCount(), g.LongCount()));
        return months.Concat(Top(titles)).Concat(Top(authors)).ToArray();
    }
    private static IEnumerable<ReadingTrendBucket> Top(IEnumerable<ReadingTrendBucket> rows)
        => rows.Where(x => x.Readers >= MinimumReaders).OrderByDescending(x => x.Readers).ThenBy(x => x.Label, StringComparer.Ordinal).ThenBy(x => x.Author, StringComparer.Ordinal).Take(TopLimit);
}
