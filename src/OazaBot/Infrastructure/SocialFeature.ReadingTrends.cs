using Discord;
using Discord.WebSocket;
using System.Globalization;

namespace OazaBot.Infrastructure;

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
public sealed partial class SocialFeature
{
    private readonly SemaphoreSlim _trendGate = new(1, 1);
    private HashSet<ulong> TrendOwners(SocketGuildUser viewer, CommunityData d)
        => ReadingTrendRules.Owners(d.Integrations.Club, d.Social, id => viewer.Guild.GetUser(id) is { } member && !member.IsBot &&
            FeatureAccessService.Evaluate(d.Access, Feature.CommunityStatistics, (IGuildUser)member).Allowed && FeatureAccessService.Evaluate(d.Access, Feature.Library, (IGuildUser)member).Allowed);
    private async Task ReadingTrendsMenu(SocketInteraction i, SocketGuildUser u)
    {
        var p = store.ReadProfile(u.Id);
        if (!store.ReadIntegrations().Club.ReadingTrends)
            throw new ArgumentException("Rozbudowane statystyki są wyłączone.");
        var b = Back(u, "stats").WithButton("Ten rok", Id(u, "trends.year"), row: 0)
            .WithButton("Poprzedni rok", Id(u, "trends.lastyear"), row: 0)
            .WithButton(p.ShareReadingTrends ? "Wycofaj zgodę" : "Dołącz do trendów", Id(u, "trendconsent." + (p.ShareReadingTrends ? "0" : "1")), disabled: !p.ShareStats && !p.ShareReadingTrends, row: 1)
            .WithButton("Widoczność i zgody", Id(u, "privacysettings"), row: 1);
        await Show(i, "📊 Trendy czytelnicze", "Popularne tytuły i autorzy (liczba różnych czytelników) oraz miesięczna liczba ukończonych książek. Tylko zakończone miesiące. Każdy prezentowany wynik wymaga co najmniej 5 uczestników, którzy dobrowolnie zgodzili się na dodatkowe zestawienia. Nie pokazujemy rankingu osób, ocen ani notatek.\n\nUdział w trendach: " + On(p.ShareReadingTrends) + ". Najpierw włącz podstawowy udział w statystykach, jeśli chcesz dołączyć.", b);
    }
    private async Task ReadingTrends(SocketInteraction i, SocketGuildUser u, string period)
    {
        var d = store.ReadSocial(x => x);
        if (!d.Integrations.Club.ReadingTrends)
            throw new ArgumentException("Rozbudowane statystyki są wyłączone.");
        var (start, end) = ReadingTrendRules.Period(Today, period);
        var b = Back(u, "trendsmenu");
        if (end < start)
        {
            await Show(i, "📊 Trendy czytelnicze", "Nie zakończył się jeszcze żaden miesiąc tego roku.", b);
            return;
        }
        var owners = TrendOwners(u, d);
        ReadingTrendBucket[] rows = [];
        if (owners.Count >= ReadingTrendRules.MinimumReaders)
        {
            if (!await _trendGate.WaitAsync(TimeSpan.FromSeconds(3)))
                throw new ArgumentException("Statystyki są chwilowo zajęte.");
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                rows = await library.TrendsAsync(owners, start, end, timeout.Token);
            }
            finally { _trendGate.Release(); }
        }
        var now = store.ReadSocial(x => x);
        if (!now.Integrations.Club.ReadingTrends || !FeatureAccessService.Evaluate(now.Access, Feature.CommunityStatistics, (IGuildUser)u).Allowed || !TrendOwners(u, now).SetEquals(owners))
            throw new ArgumentException("Zgody lub uprawnienia się zmieniły. Otwórz aktualny panel.");
        var body = new List<string> { "**Aktywność miesięczna**" };
        for (var month = start; month <= end; month = month.AddMonths(1))
        {
            var label = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            var row = rows.FirstOrDefault(x => x.Kind == "month" && x.Label == label);
            body.Add(label + ": " + (row is null ? "—" : $"{row.Books} książek"));
        }
        body.Add("");
        body.Add("**Popularne książki**");
        var books = rows.Where(x => x.Kind == "book").OrderByDescending(x => x.Readers).ThenBy(x => x.Label, StringComparer.Ordinal).ToArray();
        body.AddRange(books.Length == 0 ? new[] { "Brak wyników spełniających próg." } : books.Select(x => $"• {Safe(Clip(x.Label, 80))} — {Safe(Clip(x.Author ?? "", 50))}: {x.Readers} czyt."));
        body.Add("");
        body.Add("**Popularni autorzy**");
        var authors = rows.Where(x => x.Kind == "author").OrderByDescending(x => x.Readers).ThenBy(x => x.Label, StringComparer.Ordinal).ToArray();
        body.AddRange(authors.Length == 0 ? new[] { "Brak wyników spełniających próg." } : authors.Select(x => $"• {Safe(Clip(x.Label, 70))}: {x.Readers} czyt."));
        body.Add("");
        body.Add("— = brak udostępnianego wyniku (nie oznacza zera). Dane na podstawie dobrowolnie zapisanych lektur; nie obejmują całej Oazy.");
        await Show(i, "📊 Trendy • " + Day(start) + " – " + Day(end), string.Join("\n", body), b);
    }
}
