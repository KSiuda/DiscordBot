using OazaBot.Features.Library;
using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;

namespace OazaBot.Features.ReadingEvents.Interactions;

internal sealed class ReadingChroniclePanel(CommunityStore store, ReadingTotalsCache totalsCache)
{
    private static DateOnly Today => SocialRules.Today;
    public async Task Chronicle(SocketInteraction i, SocketGuildUser u, string period)
    {
        var d = store.ReadSocial(x => x);
        if (!FeatureDependencies.Chronicle(d.Access, d.Integrations, ((IGuildUser)u).RoleIds, Admin(u), (slot, id) => FeatureDependencies.Visible(u, slot, id)))
            throw new ArgumentException("Kronika jest wyłączona lub brak dostępnych źródeł.");
        var month = new DateOnly(Today.Year, Today.Month, 1);
        var start = period switch
        {
            "month" => month,
            "previous" => month.AddMonths(-1),
            _ => throw new ArgumentException("Nieznany okres.")
        };
        var end = start.AddMonths(1).AddDays(-1);
        if (end > Today)
            end = Today;
        var sessions = ReadingSessionPanel.SessionChannels(u, d.Integrations);
        var bingo = Can(u, d.Access, Feature.Bingo);
        var challenges = Can(u, d.Access, Feature.Challenges);
        var club = Can(u, d.Access, Feature.BookClub) && d.Integrations.Club.ReadingArchive;
        var summary = ReadingEventRules.Chronicle(d, start, end, Today, sessions, bingo, challenges, club);
        var lines = new List<string>();
        if (sessions)
            lines.Add("Zaplanowane Czytanki z terminem w okresie: " + summary.Sessions);
        if (bingo)
            lines.Add("Plansze bingo po terminie: " + summary.Boards);
        if (challenges)
            lines.Add("Zakończone wyzwania grupowe: " + summary.Challenges);
        if (club)
            lines.Add("Zarchiwizowane lektury klubu: " + summary.ClubReadings);
        if (Can(u, d.Access, Feature.CommunityStatistics))
        {
            var owners = VisibleStatsOwners(store, u);
            var totals = owners.Count >= 5 ? await totalsCache.GetAsync(owners, start, end) : new ReadingTotals(0, 0, 0);
            if (!VisibleStatsOwners(store, u).SetEquals(owners) || !Can(u, store.ReadAccess(), Feature.CommunityStatistics) || !store.ReadIntegrations().Club.ReadingChronicle)
                throw new ArgumentException("Zgody lub konfiguracja się zmieniły.");
            if (totals.Readers >= 5)
                lines.Add("Dobrowolne statystyki: " + totals.Books + " książek, " + totals.Pages + " stron.");
            else
                lines.Add("Statystyki: za mało aktywnych uczestników.");
        }
        // Recheck the relevant access/configuration after the potentially slow aggregate query.
        var current = store.Read(x => x);
        if (!current.Integrations.Club.ReadingChronicle || d.Integrations.Get(IntegrationSlot.ReadingSessionAnnouncements) != current.Integrations.Get(IntegrationSlot.ReadingSessionAnnouncements) || d.Integrations.Get(IntegrationSlot.ReadingSessionChat) != current.Integrations.Get(IntegrationSlot.ReadingSessionChat) || sessions != ReadingSessionPanel.SessionChannels(u, current.Integrations) || bingo != Can(u, current.Access, Feature.Bingo) || challenges != Can(u, current.Access, Feature.Challenges) || club != (Can(u, current.Access, Feature.BookClub) && current.Integrations.Club.ReadingArchive))
            throw new ArgumentException("Dostęp się zmienił. Odśwież kronikę.");
        var b = Back(u, "events").WithButton("Ten miesiąc", Id(u, "chronicle.month"), row: 0).WithButton("Poprzedni miesiąc", Id(u, "chronicle.previous"), row: 0);
        await Show(i, "🌴 Kronika Oazy • " + Day(start) + " – " + Day(end), (lines.Count == 0 ? "Brak dostępnych źródeł." : string.Join("\n", lines)) + "\n\nPodsumowanie danych zapisanych w bocie, nie potwierdzenie obecności ani osiągnięć poszczególnych osób. Bez automatycznej publikacji.", b);
    }
}
