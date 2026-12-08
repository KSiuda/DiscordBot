using Discord;
using Discord.WebSocket;
using OazaBot.Features.LiteraryContests;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;
namespace OazaBot.Infrastructure;

public sealed partial class SocialFeature
{
    private async Task ConfigureContestWatch(SocketInteraction i, SocketGuildUser u, ulong channel, string filter)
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
    public Task RunContestSchedulerAsync(DiscordSocketClient client, CancellationToken ct) =>
        new ContestWatchScheduler(settings, store, contests, logger).RunAsync(client, ct);
}
