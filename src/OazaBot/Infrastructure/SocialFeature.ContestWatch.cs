using Discord;
using Discord.WebSocket;
using OazaBot.Features.LiteraryContests;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;
namespace OazaBot.Infrastructure;

public sealed partial class SocialFeature
{
    public Task RunContestSchedulerAsync(DiscordSocketClient client, CancellationToken ct) =>
        new ContestWatchScheduler(settings, store, contests, logger).RunAsync(client, ct);
}
