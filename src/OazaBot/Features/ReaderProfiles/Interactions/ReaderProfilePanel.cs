using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Components;
using OazaBot.Features.CommonReadings;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;

namespace OazaBot.Features.ReaderProfiles.Interactions;

internal sealed class ReaderProfilePanel(CommunityStore store, LibraryRepository library)
{
    public Task Profile(SocketInteraction i, SocketGuildUser u) => ReaderCardHome(i, u);
    public async Task ProfileSettings(SocketInteraction i, SocketGuildUser u)
    {
        var policy = store.ReadAccess();
        var roles = ((IGuildUser)u).RoleIds;
        var canProfile = FeatureAccessService.Evaluate(policy, Feature.ReaderProfile, (IGuildUser)u).Allowed;
        var canStats = FeatureAccessService.Evaluate(policy, Feature.CommunityStatistics, (IGuildUser)u).Allowed;
        var p = store.ReadProfile(u.Id);
        var integration = store.ReadIntegrations();
        var buttons = PanelRows.Create();
        if (integration.Club.ReaderCards && canProfile)
            buttons.WithButton("Wstecz", Id(u, "profile"), ButtonStyle.Secondary, row: 4);
        else
            buttons.WithButton("Wstecz", $"privacy:{u.Id}:home", ButtonStyle.Secondary, row: 4);
        if (FeatureDependencies.Home(policy, integration, u))
            buttons.WithButton("Menu główne", $"panel:{u.Id}:nav:home", ButtonStyle.Secondary, row: 4);
        buttons.WithButton("Zamknij", Id(u, "close"), ButtonStyle.Secondary, row: 4);
        void PermissionButton(string label, string key, bool allowed, int row)
        {
            if (allowed || Admin(u))
                buttons.WithButton((allowed ? "" : "🔒 ") + label, Id(u, key), disabled: !allowed, row: row);
        }
        PermissionButton(p.ShareProfile ? "Ukryj profil" : "Udostępnij profil", "privacy.profile." + (p.ShareProfile ? "0" : "1"), p.ShareProfile || canProfile, 0);
        PermissionButton(p.ShareLibrary ? "Ukryj półki" : "Udostępnij półki", "privacy.library." + (p.ShareLibrary ? "0" : "1"), p.ShareLibrary || p.ShareProfile && canProfile && Can(u, policy, Feature.Library), 0);
        PermissionButton(p.ShareStats ? "Wyłącz statystyki" : "Dołącz do statystyk", "privacy.stats." + (p.ShareStats ? "0" : "1"), p.ShareStats || canStats, 1);
        PermissionButton("Edytuj opis", "bio", canProfile, 1);
        PermissionButton("Zobacz profil czytelnika", "reader", canProfile, 1);
        if (store.ReadIntegrations().Club.ReaderDirectory && canProfile)
            buttons.WithButton("Katalog czytelników", Id(u, "directory.0"), row: 2);
        if (store.ReadIntegrations().Club.ReaderCards && canProfile)
            buttons.WithButton("Moja wizytówka", Id(u, "profile"), row: 2);
        if (p.ListInDirectory)
            buttons.WithButton("Opuść katalog", Id(u, "directoryconsent.0"), row: 2);
        if (p.ShareReadingTrends)
            buttons.WithButton("Wycofaj zgodę na trendy", Id(u, "trendconsent.0"), row: 3);
        if (p.ShareCommonReadings)
            buttons.WithButton("Wycofaj zgodę na wspólne lektury", Id(u, "commonconsent.0"), row: 3);
        else if (store.ReadIntegrations().Club.CommonReadingDiscovery && canProfile && Can(u, policy, Feature.Library))
            buttons.WithButton("Wspólne lektury", Id(u, "common.0"), row: 3);
        buttons.WithButton("Prywatność i moje dane", $"privacy:{u.Id}:home", ButtonStyle.Secondary, row: 2);
        await Show(i, "👤 Widoczność profilu", $"Przycisk Zobacz profil czytelnika pozwala obejrzeć udostępniony profil innej osoby.\n\nProfil dla członków serwera: **{On(p.ShareProfile)}**\nUdostępnianie tytułów, autorów i półek: **{On(p.ShareLibrary)}**\nUdział w zbiorczych statystykach: **{On(p.ShareStats)}**\nKatalog czytelników: **{On(p.ListInDirectory)}**\nWspólne lektury: **{On(p.ShareCommonReadings)}**\nTrendy czytelnicze: **{On(p.ShareReadingTrends)}**\n\nUdostępniony profil obejmuje opis oraz, jeśli włączono wizytówki, dobrowolnie wpisane zainteresowania i ulubione książki.\n\n{Safe(p.Bio)}\n\nNotatki, oceny i daty ukończenia nie są udostępniane. Zgody możesz wycofać w każdej chwili.", buttons);
    }
    public async Task Reader(SocketInteraction i, SocketGuildUser u, ulong owner, int page, bool directory = false)
    {
        if (directory && (!store.ReadIntegrations().Club.ReaderDirectory || !ReaderCardRules.Listed(store.ReadProfile(owner))))
            throw new ArgumentException("Czytelnik nie jest już dostępny w katalogu.");
        if (owner == u.Id)
        {
            await Profile(i, u);
            return;
        }
        var p = store.ReadProfile(owner);
        if (!p.ShareProfile)
        {
            await Show(i, "👤 Profil czytelnika", "Ten czytelnik nie udostępnia swojego profilu. Wybierz inną osobę.", Back(u, "profile").WithButton("Wybierz czytelnika", Id(u, "reader"), row: 0));
            return;
        }
        var target = await ((IGuild)u.Guild).GetUserAsync(owner, CacheMode.AllowDownload);
        if (target is null || target.IsBot)
        {
            await Show(i, "👤 Profil czytelnika", "Czytelnik nie jest dostępny na tym serwerze.", Back(u, "profile").WithButton("Wybierz czytelnika", Id(u, "reader"), row: 0));
            return;
        }
        var policy = store.ReadAccess();
        bool Allowed(FeaturePolicy access, Feature feature, IGuildUser member) => FeatureAccessService.Evaluate(access, feature, member).Allowed;
        if (!ReleaseAccessRules.CanViewProfile(p, Allowed(policy, Feature.ReaderProfile, u), Allowed(policy, Feature.ReaderProfile, target)))
            throw new ArgumentException("Profil niedostępny.");
        var books = ReleaseAccessRules.CanViewShelf(p, true, true, Allowed(policy, Feature.Library, u), Allowed(policy, Feature.Library, target)) ?
            await library.ReadAsync(owner, d => d.Books.Where(x => x.Owner == owner).OrderByDescending(x => x.Id).Select(x => SharedReading.From(x)).ToArray()) : [];
        var live = u.Guild.GetUser(owner) as IGuildUser;
        if (live is null)
            live = await ((IGuild)u.Guild).GetUserAsync(owner, CacheMode.AllowDownload);
        if (live is null || live.IsBot)
            throw new ArgumentException("Czytelnik niedostępny.");
        policy = store.ReadAccess();
        var current = store.ReadProfile(owner);
        if (!ReleaseAccessRules.CanViewProfile(current, Allowed(policy, Feature.ReaderProfile, u), Allowed(policy, Feature.ReaderProfile, live)))
            throw new ArgumentException("Profil niedostępny.");
        var showShelf = ReleaseAccessRules.CanViewShelf(current, true, true, Allowed(policy, Feature.Library, u), Allowed(policy, Feature.Library, live));
        if (directory && (!store.ReadIntegrations().Club.ReaderDirectory || !DirectoryAvailable(u, owner) || !ReaderCardRules.Listed(current)))
            throw new ArgumentException("Czytelnik nie jest już dostępny w katalogu.");
        if (!current.ShareProfile)
        {
            await Show(i, "👤 Profil czytelnika", "Ten czytelnik nie udostępnia już swojego profilu.", Back(u, "profile").WithButton("Wybierz czytelnika", Id(u, "reader"), row: 0));
            return;
        }
        if (!showShelf)
            books = [];
        var b = Back(u, "profile").WithButton("Wybierz czytelnika", Id(u, "reader"), row: 0);
        if (directory)
            b.WithButton("Katalog", Id(u, "directory.0"), row: 0);
        if (books.Length > 12)
            page = Page(b, u, (directory ? "directorypage." : "readerpage.") + owner, page, books.Length, 12);
        else
            page = 0;
        var body = (store.ReadIntegrations().Club.ReaderCards ? ReaderCardBody(current) : Safe(current.Bio)) + (showShelf ? $"\n\nUdostępnione książki: {books.Length}\n" + string.Join("\n", books.Skip(page * 12).Take(12).Select(x => $"• {Safe(Clip(x.Title, 100))} — {Safe(Clip(x.Author, 70))} ({x.Status})")) : "\n\nBiblioteczka prywatna.");
        await Show(i, "👤 " + target.Username, body, b);
    }
    internal static string ReaderCardBody(ReaderProfile p)
    {
        var lines = new List<string>();
        lines.Add(string.IsNullOrWhiteSpace(p.Bio) ? "Jeszcze bez opisu." : Safe(p.Bio));
        if (!string.IsNullOrWhiteSpace(p.Interests))
        {
            lines.Add("");
            lines.Add("**✨ Zainteresowania czytelnicze**");
            lines.Add(Safe(p.Interests));
        }
        if (!string.IsNullOrWhiteSpace(p.Favorites))
        {
            lines.Add("");
            lines.Add("**❤️ Ulubione książki**");
            lines.AddRange(p.Favorites.Split('\n').Select(x => "• " + Safe(x)));
        }
        return string.Join("\n", lines);
    }
    public bool CanEditCard(SocketGuildUser u) => store.ReadIntegrations().Club.ReaderCards && FeatureAccessService.Evaluate(store.ReadAccess(), Feature.ReaderProfile, (IGuildUser)u).Allowed;
    private async Task ReaderCardHome(SocketInteraction i, SocketGuildUser u)
    {
        if (!CanEditCard(u))
        {
            await ProfileSettings(i, u);
            return;
        }
        var p = store.ReadProfile(u.Id);
        var b = Back(u);
        b.WithButton("Edytuj wizytówkę", Id(u, "cardedit"), ButtonStyle.Primary, row: 0)
            .WithButton("Widoczność i zgody", Id(u, "privacysettings"), row: 0);
        b.WithButton("Zobacz profil czytelnika", Id(u, "reader"), row: 1);
        if (store.ReadIntegrations().Club.ReaderDirectory)
            b.WithButton("Katalog czytelników", Id(u, "directory.0"), row: 1);
        if (store.ReadIntegrations().Club.CommonReadingDiscovery && Can(u, store.ReadAccess(), Feature.Library))
            b.WithButton("Wspólne lektury", Id(u, "common.0"), row: 1);
        b.WithButton("Prywatność i moje dane", $"privacy:{u.Id}:home", ButtonStyle.Secondary, row: 2);
        if (store.ReadIntegrations().Club.CommunityDiscoveryHome)
            b.WithButton("Odkrywaj Oazę", Id(u, "home"), row: 2);
        var body = ReaderCardBody(p) + "\n\n**Widoczność:** " + (p.ShareProfile ? "udostępniony członkom serwera" : "prywatny") +
            " • półki " + (p.ShareLibrary ? "udostępnione" : "prywatne");
        await Show(i, "👤 " + u.Username + " • mój profil", body, b);
    }
    public bool DirectoryAvailable(SocketGuildUser u, ulong owner, FeaturePolicy? policy = null)
        => u.Guild.GetUser(owner) is { } target && !target.IsBot && FeatureAccessService.Evaluate(policy ?? store.ReadAccess(), Feature.ReaderProfile, (IGuildUser)target).Allowed;
    public async Task ReaderDirectory(SocketInteraction i, SocketGuildUser u, int page)
    {
        var options = store.ReadIntegrations().Club;
        if (!options.ReaderDirectory)
            throw new ArgumentException("Katalog czytelników jest wyłączony.");
        var ids = store.ReadSocial(d => ReaderCardRules.Directory(d.Integrations.Club, d.Social, u.Id, id => DirectoryAvailable(u, id, d.Access)));
        var entries = ids.Select(id => u.Guild.GetUser(id)).Where(x => x is not null).Select(x => x!).OrderBy(x => x.Username, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id).ToArray();
        var b = Back(u, "profile");
        page = Page(b, u, "directory", page, entries.Length, 10);
        Select(b, u, "directoryread", "Wybierz czytelnika", entries.Skip(page * 10).Take(10).Select(x => (x.Username, x.Id.ToString(), (string?)null)));
        var p = store.ReadProfile(u.Id);
        b.WithButton(p.ListInDirectory ? "Opuść katalog" : "Dołącz do katalogu", Id(u, "directoryconsent." + (p.ListInDirectory ? "0" : "1")), disabled: !p.ShareProfile && !p.ListInDirectory, row: 1);
        b.WithButton("Widoczność i zgody", Id(u, "privacysettings"), row: 1);
        await Show(i, "👥 Katalog czytelników", (entries.Length == 0 ? "Nie znaleziono innych dostępnych czytelników, którzy zgodzili się na widoczność w katalogu." : $"Dostępni czytelnicy: **{entries.Length}**\nStrona {page + 1}/{(entries.Length + 9) / 10}") +
            "\n\nKatalog jest dobrowolny. Samo udostępnienie profilu nie dodaje Cię do niego. Najpierw udostępnij profil, jeśli chcesz dołączyć.", b);
    }
    public async Task OpenDirectoryReader(SocketInteraction i, SocketGuildUser u, ulong owner)
    {
        if (!store.ReadIntegrations().Club.ReaderDirectory || !DirectoryAvailable(u, owner) || !ReaderCardRules.Listed(store.ReadProfile(owner)))
            throw new ArgumentException("Czytelnik nie jest już dostępny w katalogu.");
        await Reader(i, u, owner, 0, true);
    }
}
