using Discord;
using Discord.WebSocket;
using System.Globalization;
using OazaBot.Features.ReadingTrends;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;

namespace OazaBot.Features.ReadingTrends.Interactions;

internal sealed class ReadingTrendPanel(CommunityStore store, LibraryRepository library)
{
    private readonly SemaphoreSlim _trendGate = new(1, 1);
    private HashSet<ulong> TrendOwners(SocketGuildUser viewer, CommunityData d)
        => ReadingTrendRules.Owners(d.Integrations.Club, d.Social, id => viewer.Guild.GetUser(id) is { } member && !member.IsBot &&
            FeatureAccessService.Evaluate(d.Access, Feature.CommunityStatistics, (IGuildUser)member).Allowed && FeatureAccessService.Evaluate(d.Access, Feature.Library, (IGuildUser)member).Allowed);
    public async Task ReadingTrendsMenu(SocketInteraction i, SocketGuildUser u)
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
    public async Task ReadingTrends(SocketInteraction i, SocketGuildUser u, string period)
    {
        var d = store.ReadSocial(x => x);
        if (!d.Integrations.Club.ReadingTrends)
            throw new ArgumentException("Rozbudowane statystyki są wyłączone.");
        var (start, end) = ReadingTrendRules.Period(SocialRules.Today, period);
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
