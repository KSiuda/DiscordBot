using Discord;
using Discord.WebSocket;

namespace OazaBot.Infrastructure;

// A narrow projection: no notes, ratings, completion dates, progress or page counts.
public sealed record SharedReading(ulong Owner, string Title, string Author, string? Isbn, string Status)
{
    public static SharedReading From(Book b) => new(b.Owner, b.Title, b.Author, b.Isbn, b.Status);
}
public sealed record CommonReading(string Title, string Author, string Mine, string Theirs);
public static class CommonReadingRules
{
    public const int BatchSize = 10;
    public static bool Consented(ReaderProfile p) => p.ShareProfile && p.ShareLibrary && p.ShareCommonReadings;
    public static bool Enabled(ClubOptions options, ReaderProfile p, bool profileAccess, bool libraryAccess)
        => options.CommonReadingDiscovery && Consented(p) && profileAccess && libraryAccess;
    public static ulong[] Candidates(ClubOptions options, SocialData social, ulong viewer, Func<ulong, bool> available)
        => !options.CommonReadingDiscovery || !Consented(SocialRules.Profile(social, viewer)) ? [] :
            social.Profiles.Where(x => x.Key != 0 && x.Key != viewer && Consented(x.Value) && available(x.Key)).Select(x => x.Key).Order().ToArray();
    public static bool ActiveStatus(string status) => status is "planowana" or "czytana" or "przeczytana";
    public static CommonReading[] Compare(ulong viewer, ulong target, IEnumerable<SharedReading> own, IEnumerable<SharedReading> other, bool editions)
    {
        if (viewer == 0 || target == 0 || viewer == target)
            return [];
        var mine = own.Where(b => b.Owner == viewer && ActiveStatus(b.Status)).ToArray();
        var theirs = other.Where(b => b.Owner == target && ActiveStatus(b.Status)).ToArray();
        var names = theirs.ToLookup(x => (BookIdentity.Normalize(x.Title), BookIdentity.Normalize(x.Author)));
        var isbns = theirs.Where(x => BookIdentity.Isbn(x.Isbn) is not null).ToLookup(x => BookIdentity.Isbn(x.Isbn)!);
        var used = new HashSet<(string, string)>();
        var result = new List<CommonReading>();
        foreach (var b in mine.OrderBy(x => x.Status == "czytana" ? 0 : x.Status == "planowana" ? 1 : 2).ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase))
        {
            var key = (BookIdentity.Normalize(b.Title), BookIdentity.Normalize(b.Author));
            if (!used.Add(key))
                continue;
            var isbn = BookIdentity.Isbn(b.Isbn);
            var candidate = names[key].AsEnumerable();
            if (isbn is not null)
                candidate = candidate.Concat(isbns[isbn]);
            var identity = new ConnectedBook(b.Title, b.Author, isbn);
            var match = candidate.FirstOrDefault(x => identity.Matches(x.Title, x.Author, x.Isbn, editions));
            if (match is not null)
                result.Add(new(b.Title, b.Author, b.Status, match.Status));
            else
                used.Remove(key);
        }
        return result.ToArray();
    }
}

public sealed partial class SocialFeature
{
    private bool CommonAvailable(SocketGuildUser u, ulong owner, FeaturePolicy policy)
        => u.Guild.GetUser(owner) is { } target && !target.IsBot &&
          FeatureAccessService.Evaluate(policy, Feature.ReaderProfile, (IGuildUser)target).Allowed &&
          FeatureAccessService.Evaluate(policy, Feature.Library, (IGuildUser)target).Allowed;
    private static string ShelfName(string status) => status switch { "planowana" => "Chcę przeczytać", "czytana" => "Czytam", "przeczytana" => "Przeczytana", _ => "—" };
    private bool CanDiscoverCommon(SocketGuildUser u, CommunityData d)
        => CommonReadingRules.Enabled(d.Integrations.Club, SocialRules.Profile(d.Social, u.Id),
            FeatureAccessService.Evaluate(d.Access, Feature.ReaderProfile, (IGuildUser)u).Allowed,
            FeatureAccessService.Evaluate(d.Access, Feature.Library, (IGuildUser)u).Allowed);
    private async Task CommonReadings(SocketInteraction i, SocketGuildUser u, int page)
    {
        var d = store.ReadSocial(x => x);
        var p = SocialRules.Profile(d.Social, u.Id);
        if (!d.Integrations.Club.CommonReadingDiscovery)
            throw new ArgumentException("Odkrywanie wspólnych lektur jest wyłączone.");
        var b = Back(u);
        b.WithButton(p.ShareCommonReadings ? "Wycofaj zgodę" : "Dołącz do odkrywania", Id(u, "commonconsent." + (p.ShareCommonReadings ? "0" : "1")),
            disabled: !p.ShareCommonReadings && (!p.ShareProfile || !p.ShareLibrary || !FeatureAccessService.Evaluate(d.Access, Feature.Library, (IGuildUser)u).Allowed), row: 1);
        b.WithButton("Widoczność i zgody", Id(u, "privacysettings"), row: 1);
        if (!CanDiscoverCommon(u, d))
        {
            await Show(i, "📚 Wspólne lektury", "Aby uczestniczyć, udostępnij profil i półki, a następnie osobno wyraź zgodę. Wyniki porównują wyłącznie tytuły, autorów, ISBN oraz statusy. Nie są udostępniane oceny, notatki ani daty. Zgodę można wycofać.", b);
            return;
        }
        var candidates = CommonReadingRules.Candidates(d.Integrations.Club, d.Social, u.Id, id => CommonAvailable(u, id, d.Access));
        var entries = candidates.Select(id => u.Guild.GetUser(id)).Where(x => x is not null).Select(x => x!).OrderBy(x => x.Username, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id).ToArray();
        page = Page(b, u, "common", page, entries.Length, CommonReadingRules.BatchSize);
        var selected = entries.Skip(page * CommonReadingRules.BatchSize).Take(CommonReadingRules.BatchSize).Select(x => x.Id).ToHashSet();
        // One bounded query; never read shelves of nonconsenting candidates.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var rows = await library.SharedReadingsAsync(selected.Append(u.Id).ToHashSet(), timeout.Token);
        var now = store.ReadSocial(x => x);
        if (!CanDiscoverCommon(u, now))
            throw new ArgumentException("Zgody lub uprawnienia się zmieniły. Otwórz aktualny panel.");
        var valid = CommonReadingRules.Candidates(now.Integrations.Club, now.Social, u.Id, id => CommonAvailable(u, id, now.Access)).ToHashSet();
        var matches = new List<(ulong Id, int Count, string Name)>();
        foreach (var entry in entries.Skip(page * CommonReadingRules.BatchSize).Take(CommonReadingRules.BatchSize))
        {
            if (!valid.Contains(entry.Id))
                continue;
            var common = CommonReadingRules.Compare(u.Id, entry.Id, rows, rows, now.Integrations.Club.MatchBookEditions);
            if (common.Length > 0)
                matches.Add((entry.Id, common.Length, entry.Username));
        }
        Select(b, u, "commonreader", "Zobacz wspólne tytuły", matches.OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(x => (x.Name, x.Id.ToString(), (string?)$"{x.Count} wspólnych tytułów")));
        var body = entries.Length == 0 ? "Nie ma innych dostępnych uczestników." : $"Przeglądasz uczestników {page * CommonReadingRules.BatchSize + 1}–{Math.Min(entries.Length, (page + 1) * CommonReadingRules.BatchSize)} z {entries.Length}.\n" +
            (matches.Count == 0 ? "Na tej stronie nie znaleziono wspólnych tytułów." : string.Join("\n", matches.OrderByDescending(x => x.Count).Select(x => $"• {Safe(Clip(x.Name, 80))}: {x.Count} wspólnych tytułów")));
        await Show(i, "📚 Wspólne lektury", body + "\n\nTo nie ranking podobieństwa. Wyniki są przeliczane po otwarciu strony i dotyczą tylko dobrowolnych uczestników.", b);
    }
    private async Task CommonReader(SocketInteraction i, SocketGuildUser u, ulong target, int page)
    {
        var d = store.ReadSocial(x => x);
        if (!CanDiscoverCommon(u, d) || !CommonReadingRules.Candidates(d.Integrations.Club, d.Social, u.Id, id => CommonAvailable(u, id, d.Access)).Contains(target))
            throw new ArgumentException("Porównanie nie jest dostępne.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var rows = await library.SharedReadingsAsync(new HashSet<ulong> { u.Id, target }, timeout.Token);
        var now = store.ReadSocial(x => x);
        if (!CanDiscoverCommon(u, now) || !CommonReadingRules.Consented(SocialRules.Profile(now.Social, target)) || !CommonAvailable(u, target, now.Access) || u.Guild.GetUser(target) is not { } member)
            throw new ArgumentException("Zgody lub uprawnienia się zmieniły.");
        var matches = CommonReadingRules.Compare(u.Id, target, rows, rows, now.Integrations.Club.MatchBookEditions);
        var b = Back(u, "common.0");
        page = Page(b, u, "commonpage." + target, page, matches.Length, 8);
        var body = matches.Length == 0 ? "Nie ma już wspólnych tytułów." : string.Join("\n\n", matches.Skip(page * 8).Take(8).Select(x => $"**{Safe(Clip(x.Title, 100))}** — {Safe(Clip(x.Author, 70))}\nTy: {ShelfName(x.Mine)} • Drugi czytelnik: {ShelfName(x.Theirs)}"));
        await Show(i, "📚 Wspólne lektury • " + member.Username, body, b);
    }
}
