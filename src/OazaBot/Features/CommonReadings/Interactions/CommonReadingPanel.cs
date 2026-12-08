using Discord;
using Discord.WebSocket;
using OazaBot.Features.CommonReadings;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;

namespace OazaBot.Features.CommonReadings.Interactions;

internal sealed class CommonReadingPanel(CommunityStore store, LibraryRepository library)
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
    public async Task CommonReadings(SocketInteraction i, SocketGuildUser u, int page)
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
    public async Task CommonReader(SocketInteraction i, SocketGuildUser u, ulong target, int page)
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
