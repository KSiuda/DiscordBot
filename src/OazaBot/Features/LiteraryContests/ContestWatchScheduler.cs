using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;

namespace OazaBot.Features.LiteraryContests;

// Keeps the existing per-guild worker lifecycle and shared catalog instance.
internal sealed class ContestWatchScheduler(BotSettings settings, CommunityStore store, ContestCatalog contests, ILogger logger)
{
    public async Task RunAsync(DiscordSocketClient client, CancellationToken ct)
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
                        var fresh = ContestWatchRules.Fresh(feed.Entries, watch, SocialRules.Today);
                        if (fresh.Length > 0 && store.ContestWatchCurrent(watch.Revision))
                        {
                            var body = "✍ **Nowe nabory literackie w katalogu Oazy**\n" + string.Join("\n", fresh.Select(e => $"• {Safe(Clip(e.Title, 130))} — {Day(e.Deadline)}")) + "\n" + ContestCatalog.Site;
                            await ch.SendMessageAsync(body, allowedMentions: AllowedMentions.None);
                            await store.ChangeSocialAsync(d => ContestWatchRules.MarkSeen(d.Social, watch.Revision, fresh), ct);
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
