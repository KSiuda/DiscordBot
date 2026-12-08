using Discord;
using Discord.WebSocket;
namespace OazaBot.Infrastructure;

public sealed partial class SocialFeature
{
    private static bool ContestMatches(LiteraryContest e, string filter) => filter == "all" || e.Category.Contains(filter, StringComparison.OrdinalIgnoreCase);
    private static bool ContestOpen(LiteraryContest e) => e.Deadline >= Today && (e.Start is null || e.Start <= Today);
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
        var seen = feed.Entries.Where(x => ContestMatches(x, filter) && ContestOpen(x)).Select(x => x.Id).Distinct().ToArray();
        await store.ChangeAuditedAsync(u.Id, "Ustawiono ogłoszenia konkursów", channel.ToString(), d => { d.Social.ContestWatch = new(channel, filter, seen, Guid.NewGuid().ToString("N")); return true; }, social: true);
        await Show(i, "✍ Powiadomienia konkursowe", $"Nowe nabory: <#{channel}> • {Safe(filter == "all" ? "Wszystkie" : filter)}. Bot nie opublikuje całej dotychczasowej listy.", Back(u, "contest"));
    }
    public async Task RunContestSchedulerAsync(DiscordSocketClient client, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var watch = store.ReadContestWatch();
                if (store.ReadAccess().Mode(Feature.LiteraryContests) != AccessMode.Disabled && watch is not null && client.ConnectionState == ConnectionState.Connected && client.GetGuild(settings.GuildId) is { } guild && guild.GetTextChannel(watch.Channel) is { } ch)
                {
                    var permissions = guild.CurrentUser.GetPermissions(ch);
                    if (permissions.ViewChannel && permissions.SendMessages)
                    {
                        var feed = await contests.GetAsync(ct);
                        var seen = watch.Seen.ToHashSet(StringComparer.Ordinal);
                        var fresh = feed.Entries.Where(e => ContestMatches(e, watch.Filter) && ContestOpen(e) && !seen.Contains(e.Id)).Take(8).ToArray();
                        if (fresh.Length > 0 && store.ContestWatchCurrent(watch.Revision))
                        {
                            var body = "✍ **Nowe nabory literackie w katalogu Oazy**\n" + string.Join("\n", fresh.Select(e => $"• {Safe(Clip(e.Title, 130))} — {Day(e.Deadline)}")) + "\n" + ContestCatalog.Site;
                            await ch.SendMessageAsync(body, allowedMentions: AllowedMentions.None);
                            await store.ChangeSocialAsync(d =>
                            {
                                var current = d.Social.ContestWatch;
                                if (current?.Revision != watch.Revision)
                                    return false;
                                d.Social.ContestWatch = current with
                                {
                                    Seen = current.Seen.Concat(fresh.Select(x => x.Id)).Distinct().TakeLast(10000).ToArray()
                                };
                                return true;
                            }, ct);
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogWarning("Contest watch failed: {Type}", e.GetType().Name); }
            await Task.Delay(TimeSpan.FromMinutes(15), ct);
        }
    }
}
