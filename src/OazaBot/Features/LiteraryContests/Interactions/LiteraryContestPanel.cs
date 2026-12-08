using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;

namespace OazaBot.Features.LiteraryContests.Interactions;

internal sealed class LiteraryContestPanel(CommunityStore store, ContestCatalog contests)
{
    private static DateOnly Today => SocialRules.Today;

    public async Task Contests(SocketInteraction i, SocketGuildUser u, string filter, int page)
    {
        var feed = await contests.GetAsync();
        var items = feed.Entries.Where(x => ContestWatchRules.Matches(x, filter, Today)).ToArray();
        var b = Back(u);
        page = Page(b, u, "contestpage." + filter, page, items.Length);
        Select(b, u, "contestfilter", "Rodzaj konkursu", new[] { ("Wszystkie", "all", (string?)null), ("Proza", "Proza", null), ("Poezja", "Poezja", null), ("Inne", "Inne", null) });
        Select(b, u, "contestselect", "Wybierz konkurs", items.Skip(page * 20).Take(20).Select(x => (x.Title, x.Id, (string?)Day(x.Deadline))), 1);
        if (Admin(u))
        {
            b.WithButton("Ustaw powiadomienia", Id(u, "watch"), row: 2);
            if (store.HasContestWatch())
                b.WithButton("Wyłącz powiadomienia", Id(u, "unwatch"), ButtonStyle.Secondary, row: 2);
        }
        await Show(i, "✍ Konkursy literackie", $"{items.Length} otwartych naborów z datą końcową • aktualizacja katalogu: {Safe(feed.Updated)}\n[Otwórz pełny katalog]({ContestCatalog.Site})\nSprawdź regulamin u organizatora; data aktualizacji nie oznacza ponownej weryfikacji.", b);
    }
    public async Task ContestDetail(SocketInteraction i, SocketGuildUser u, string id)
    {
        var feed = await contests.GetAsync();
        var x = feed.Entries.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Konkurs zniknął z katalogu.");
        var b = Back(u, "contest");
        if (x.Deadline >= Today)
        {
            var access = FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Reminders, (IGuildUser)u);
            if (access.Allowed)
                Select(b, u, "contestrem." + id, "Przypomnij przed terminem", new[] { ("Dzień wcześniej", "1", (string?)null), ("3 dni wcześniej", "3", null), ("Tydzień wcześniej", "7", null) });
            else if (Admin(u))
                b.WithButton("🔒 Przypomnienia wyłączone", Id(u, "contestrem." + id), disabled: true, row: 0);
        }
        await Show(i, "✍ " + x.Title, $"Termin: **{Day(x.Deadline)}** • {Safe(x.DeadlineType)}\n{Safe(x.Category)}\n\n{Safe(x.Summary)}\n\n{Safe(x.Length)}\n\n[Regulamin / źródło]({x.Link.Replace(")", "%29").Replace(" ", "%20")})", b);
    }

    public async Task ConfigureContestWatch(SocketInteraction i, SocketGuildUser u, ulong channel, string filter)
    {
        RequireAdmin(u);
        var ch = Channel(u, channel);
        var perms = u.Guild.CurrentUser.GetPermissions(ch);
        if (!perms.ViewChannel || !perms.SendMessages)
            throw new ArgumentException("Bot musi móc wysyłać wiadomości na wybranym kanale.");
        if (filter is not ("all" or "Proza" or "Poezja" or "Inne"))
            throw new ArgumentException("Nieznany filtr.");
        var feed = await contests.GetAsync();
        // Existing open entries form the baseline. Upcoming entries are notified when they open.
        var seen = ContestWatchRules.Baseline(feed.Entries, filter, Today);
        await store.ChangeAuditedAsync(u.Id, "Ustawiono ogłoszenia konkursów", channel.ToString(), d => { d.Social.ContestWatch = new(channel, filter, seen, Guid.NewGuid().ToString("N")); return true; }, social: true);
        await Show(i, "✍ Powiadomienia konkursowe", $"Nowe nabory: <#{channel}> • {Safe(filter == "all" ? "Wszystkie" : filter)}. Bot nie opublikuje całej dotychczasowej listy.", Back(u, "contest"));
    }

    public async Task DisableWatchAsync(SocketInteraction i, SocketGuildUser u)
    {
        RequireAdmin(u);
        await store.ChangeAuditedAsync(u.Id, "Wyłączono ogłoszenia konkursów", "konkursy", d => { d.Social.ContestWatch = null; return true; }, social: true);
        await Contests(i, u, "all", 0);
    }

    public async Task OpenWatchFormAsync(SocketMessageComponent component, SocketGuildUser u)
    {
        RequireAdmin(u);
        var m = Modal(u, "watch", "Powiadomienia o konkursach").AddSelectMenu("Kanał ogłoszeń", "channel", type: ComponentType.ChannelSelect, channelTypes: [ChannelType.Text]);
        Choice(m, "Rodzaj konkursu", "filter", new[] { ("Wszystkie", "all"), ("Proza", "Proza"), ("Poezja", "Poezja"), ("Inne", "Inne") });
        await component.RespondWithModalAsync(m.Build());
    }

    public async Task AddReminderAsync(SocketInteraction i, SocketGuildUser u, string contestId, string value)
    {
        FeatureAccessService.Require(store.ReadAccess(), Feature.Reminders, (IGuildUser)u);
        var f = await contests.GetAsync();
        var contest = f.Entries.FirstOrDefault(x => x.Id == contestId) ?? throw new ArgumentException("Konkurs niedostępny.");
        int days = int.TryParse(value, out var number) ? number : throw new ArgumentException("Nieprawidłowy wybór.");
        if (days is not (1 or 3 or 7))
            throw new ArgumentException("Nieprawidłowy termin.");
        var local = contest.Deadline.AddDays(-days).ToDateTime(new TimeOnly(9, 0));
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        var due = new DateTimeOffset(local, zone.GetUtcOffset(local));
        if (due <= DateTimeOffset.UtcNow)
            throw new ArgumentException("Ten termin przypomnienia już minął.");
        await store.ChangeAsync(d => { FeatureAccessService.Require(d.Access, Feature.LiteraryContests, (IGuildUser)u); FeatureAccessService.Require(d.Access, Feature.Reminders, (IGuildUser)u); var message = "Konkurs: " + contest.Title + " • termin " + Day(contest.Deadline); if (d.Reminders.Any(r => r.Owner == u.Id && r.Channel == 0 && r.Due == due && r.Text == message)) return 0; return CommunityRules.AddReminder(d, u.Id, 0, due, message); });
        await Show(i, "🔔 Przypomnienie ustawione", $"Otrzymasz DM <t:{due.ToUnixTimeSeconds()}:F>.", Back(u, "contest"));
    }
}
