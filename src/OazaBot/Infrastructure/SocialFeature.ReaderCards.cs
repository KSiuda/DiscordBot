using Discord;
using Discord.WebSocket;

namespace OazaBot.Infrastructure;

public static class ReaderCardRules
{
    public static string CleanFavorites(string input)
    {
        var lines = input.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length > 5 || lines.Any(x => x.Length > 100 || x.Any(char.IsControl)))
            throw new ArgumentException("Podaj maksymalnie 5 ulubionych książek, po jednej w wierszu (do 100 znaków każda).");
        if (lines.Distinct(StringComparer.OrdinalIgnoreCase).Count() != lines.Length)
            throw new ArgumentException("Ulubione książki nie mogą się powtarzać.");
        return string.Join("\n", lines);
    }
    public static string CleanInterests(string input)
    {
        var value = input.Trim();
        if (value.Length > 200 || value.Any(char.IsControl))
            throw new ArgumentException("Zainteresowania: do 200 znaków, w jednym wierszu.");
        return value;
    }
    public static bool Listed(ReaderProfile p) => p.ShareProfile && p.ListInDirectory;
    public static ulong[] Directory(ClubOptions options, SocialData social, ulong viewer, Func<ulong, bool> available)
        => !options.ReaderDirectory ? [] : social.Profiles.Where(x => x.Key != 0 && x.Key != viewer && Listed(x.Value) && available(x.Key)).Select(x => x.Key).Order().ToArray();
    public static ReaderProfile Edit(ReaderProfile p, string bio, string interests, string favorites)
    {
        if (bio.Length > 300)
            throw new ArgumentException("Opis: maksymalnie 300 znaków.");
        return p with
        {
            Bio = bio.Trim(),
            Interests = CleanInterests(interests),
            Favorites = CleanFavorites(favorites)
        };
    }
}
public sealed partial class SocialFeature
{
    private static string ReaderCardBody(ReaderProfile p)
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
    private bool CanEditCard(SocketGuildUser u) => store.ReadIntegrations().Club.ReaderCards && FeatureAccessService.Evaluate(store.ReadAccess(), Feature.ReaderProfile, (IGuildUser)u).Allowed;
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
    private bool DirectoryAvailable(SocketGuildUser u, ulong owner, FeaturePolicy? policy = null)
        => u.Guild.GetUser(owner) is { } target && !target.IsBot && FeatureAccessService.Evaluate(policy ?? store.ReadAccess(), Feature.ReaderProfile, (IGuildUser)target).Allowed;
    private async Task ReaderDirectory(SocketInteraction i, SocketGuildUser u, int page)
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
    private async Task OpenDirectoryReader(SocketInteraction i, SocketGuildUser u, ulong owner)
    {
        if (!store.ReadIntegrations().Club.ReaderDirectory || !DirectoryAvailable(u, owner) || !ReaderCardRules.Listed(store.ReadProfile(owner)))
            throw new ArgumentException("Czytelnik nie jest już dostępny w katalogu.");
        await Reader(i, u, owner, 0, true);
    }
}
