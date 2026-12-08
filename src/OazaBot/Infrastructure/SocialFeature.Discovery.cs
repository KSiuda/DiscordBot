using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Components;
using OazaBot.Features.BookClub;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;

namespace OazaBot.Infrastructure;

public sealed record DiscoveryPlace(IntegrationSlot Slot, ulong ChannelId, string Label);
public static class CommunityDiscoveryRules
{
    // Existing Discord destinations, not new bot-managed groups or forums.
    private static readonly (IntegrationSlot Slot, string Label, bool Club)[] Destinations = [
        (IntegrationSlot.BuddyRead,"Wspólne czytanie (Buddy Read)",false),
        (IntegrationSlot.Reviews,"Recenzje książek",false),
        (IntegrationSlot.BookDiscussions,"Dyskusje o książkach",false),
        (IntegrationSlot.Tbr,"Plany czytelnicze",false),
        (IntegrationSlot.Challenges,"Wyzwania czytelnicze",false),
        (IntegrationSlot.BookJournal,"Dzienniki czytelnicze",false),
        (IntegrationSlot.NextRead,"Pick My Next Read",false),
        (IntegrationSlot.ReadingSessionAnnouncements,"Czytanki — ogłoszenia",false),
        (IntegrationSlot.ReadingSessionChat,"Czytanki — rozmowy",false),
        (IntegrationSlot.LiteraryContests,"Konkursy literackie",false),
        (IntegrationSlot.DailyQuestion,"Pytanie dnia",false),
        (IntegrationSlot.ClubAnnouncements,"Ogłoszenia klubu książki",true),
        (IntegrationSlot.ClubCurrentBook,"Książka miesiąca",true),
        (IntegrationSlot.ClubDiscussion,"Dyskusje klubowe",true),
        (IntegrationSlot.ClubArchive,"Archiwum klubu",true)
    ];
    public static DiscoveryPlace[] Places(ServerIntegrations s, bool clubAllowed, Func<IntegrationSlot, ulong, bool> visible)
    {
        if (!s.Club.CommunityPlaceLinks)
            return [];
        var result = new List<DiscoveryPlace>();
        var seen = new HashSet<ulong>();
        foreach (var (slot, label, club) in Destinations)
        {
            if (club && !clubAllowed)
                continue;
            var id = s.Get(slot);
            if (id != 0 && !seen.Contains(id) && visible(slot, id))
            {
                seen.Add(id);
                result.Add(new(slot, id, label));
            }
        }
        return result.ToArray();
    }
    public static bool ShowShelf(ClubOptions options, bool libraryAllowed) => options.ShelfDiscussionDiscovery && libraryAllowed;
    public static bool ShowClub(bool clubAllowed, Proposal? book) => clubAllowed && book is not null;
}

public sealed partial class SocialFeature
{
    private bool Can(SocketGuildUser user, FeaturePolicy policy, Feature feature)
        => FeatureAccessService.Evaluate(policy, feature, (IGuildUser)user).Allowed;
    private static bool PlaceVisible(SocketGuildUser user, IntegrationSlot slot, ulong id) => FeatureDependencies.Visible(user, slot, id);
    private async Task DiscoveryHome(SocketInteraction i, SocketGuildUser u)
    {
        var d = store.Read(x => x);
        var policy = d.Access;
        var options = d.Integrations.Club;
        if (!options.CommunityDiscoveryHome)
        {
            await LegacySocialHome(i, u);
            return;
        }
        var b = PanelRows.Create().WithButton("Menu główne", $"panel:{u.Id}:nav:home", ButtonStyle.Secondary, row: 4)
            .WithButton("Zamknij", Id(u, "close"), ButtonStyle.Secondary, row: 4);
        var lines = new List<string> { "**Znajdź coś dla siebie na Oazie**", "Odkrywaj istniejące dyskusje, wspólne lektury i aktywności czytelnicze." };
        var club = Can(u, policy, Feature.BookClub);
        var lib = Can(u, policy, Feature.Library);
        if (CommunityDiscoveryRules.ShowClub(club, d.CurrentClubBook))
        {
            var book = d.CurrentClubBook!;
            lines.Add("");
            lines.Add("**📖 Klub książki**");
            lines.Add(Safe(Clip(book.Title, 180)) + " — " + Safe(Clip(book.Author, 120)));
            if (d.Meeting is { } m && m.BookId == book.Id)
                lines.Add($"Spotkanie: <t:{m.Start.ToUnixTimeSeconds()}:F>");
            else if (options.MeetingPoll)
            {
                if (ClubMeetingPollRules.Current(d)?.Open == true)
                    lines.Add("Trwa ankieta terminów.");
                else if (ClubMeetingPollRules.SelectedDate(d) is { } selected)
                    lines.Add($"Wybrany termin: <t:{selected.ToUnixTimeSeconds()}:F>");
            }
        }
        if (club)
            b.WithButton("Klub książki", $"panel:{u.Id}:nav:club", row: 0);
        if (lib)
            b.WithButton("Moja biblioteczka", $"panel:{u.Id}:nav:books", row: 0);
        if (Can(u, policy, Feature.ReaderProfile))
            b.WithButton("Mój profil", Id(u, "profile"), row: 0);
        if (CommunityDiscoveryRules.ShowShelf(options, lib))
        {
            lines.Add("");
            lines.Add("**🔎 Twoje lektury w Oazie**");
            lines.Add("Sprawdź, czy ktoś dyskutuje o książkach z Twoich półek.");
            b.WithButton("Dyskusje do moich lektur", $"panel:{u.Id}:ux:discussions.planowana.0", row: 1);
        }
        if (options.CommunityPlaceLinks)
        {
            var places = CommunityDiscoveryRules.Places(d.Integrations, club, (slot, id) => PlaceVisible(u, slot, id));
            if (places.Length > 0)
            {
                lines.Add("");
                lines.Add("**🌴 Miejsca na Oazie**");
                lines.Add(string.Join(" • ", places.Take(3).Select(x => x.Label)) + (places.Length > 3 ? " i więcej" : "") + ".");
            }
            if (places.Length > 0)
                b.WithButton("Miejsca na Oazie", Id(u, "places"), row: 1);
        }
        if (Can(u, policy, Feature.CommunityStatistics))
            b.WithButton("Statystyki Oazy", Id(u, "stats"), row: 2);
        if (options.ReaderDirectory && Can(u, policy, Feature.ReaderProfile))
            b.WithButton("Katalog czytelników", Id(u, "directory.0"), row: 2);
        if (options.CommonReadingDiscovery && lib && Can(u, policy, Feature.ReaderProfile))
            b.WithButton("Wspólne lektury", Id(u, "common.0"), row: 2);
        if (FeatureDependencies.Events(policy, d.Integrations, u))
            b.WithButton("Wydarzenia czytelnicze", Id(u, "events"), row: 1);
        b.WithButton("Narzędzia czytelnicze", Id(u, "tools"), row: 3);
        b.WithButton("Prywatność i moje dane", $"privacy:{u.Id}:home", ButtonStyle.Secondary, row: 3);
        lines.Add("");
        lines.Add("To prywatny panel. Twoja biblioteczka i profil nie są udostępniane bez Twojej zgody.");
        await Show(i, "🌴 Odkrywaj Oazę", string.Join("\n", lines), b);
    }
    private async Task DiscoveryPlaces(SocketInteraction i, SocketGuildUser u)
    {
        var d = store.Read(x => x);
        if (!d.Integrations.Club.CommunityPlaceLinks)
            throw new ArgumentException("Odkrywanie miejsc jest wyłączone.");
        var places = CommunityDiscoveryRules.Places(d.Integrations, Can(u, d.Access, Feature.BookClub), (slot, id) => PlaceVisible(u, slot, id));
        var body = places.Length == 0 ? "Nie ma obecnie dostępnych przypisanych miejsc. Administrator może skonfigurować integracje z istniejącymi kanałami." :
            "Wybierz miejsce, aby przejść do istniejącego kanału lub forum.\n\n" + string.Join("\n", places.Select(x => $"• [{x.Label}](https://discord.com/channels/{u.Guild.Id}/{x.ChannelId})"));
        await Show(i, "🌴 Miejsca na Oazie", body, Back(u));
    }
}
