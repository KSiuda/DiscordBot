using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;

namespace OazaBot.DiscordTransport.Interactions;

// Shared access predicates for social interaction handlers; authorization remains at routing and mutation boundaries.
internal static class SocialInteractionAccess
{
    public static bool Admin(SocketGuildUser u) => u.GuildPermissions.ManageGuild;
    public static void RequireAdmin(SocketGuildUser u)
    {
        if (!Admin(u))
            throw new ArgumentException("Brak uprawnień.");
    }
    public static bool Can(SocketGuildUser user, FeaturePolicy policy, Feature feature)
        => FeatureAccessService.Evaluate(policy, feature, (IGuildUser)user).Allowed;
    public static SocketTextChannel Channel(SocketGuildUser u, ulong id, bool create = false)
    {
        var ch = u.Guild.GetTextChannel(id);
        if (ch is null || ch.GetType() != typeof(SocketTextChannel) || !u.GetPermissions(ch).ViewChannel || !u.GetPermissions(ch).SendMessages)
            throw new ArgumentException("Kanał niedostępny.");
        if (create)
        {
            var bot = u.Guild.CurrentUser.GetPermissions(ch);
            if (!u.GetPermissions(ch).CreatePublicThreads || !bot.CreatePublicThreads || !bot.ViewChannel || !bot.SendMessages || !bot.SendMessagesInThreads)
                throw new ArgumentException("Ty i bot potrzebujecie uprawnień do tworzenia i używania publicznych wątków.");
        }
        return ch;
    }
    public static HashSet<ulong> VisibleStatsOwners(CommunityStore store, SocketGuildUser u) => store.ReadSocial(d => ReleaseAccessRules.StatisticsOwners(d.Social, id => u.Guild.GetUser(id) is { } member && !member.IsBot && Can(member, d.Access, Feature.CommunityStatistics) && Can(member, d.Access, Feature.Library)));
    public static bool SessionChannels(SocketGuildUser u, ServerIntegrations s)
        => s.Club.ReadingSessions && FeatureDependencies.Visible(u, IntegrationSlot.ReadingSessionAnnouncements, s.Get(IntegrationSlot.ReadingSessionAnnouncements)) && FeatureDependencies.Visible(u, IntegrationSlot.ReadingSessionChat, s.Get(IntegrationSlot.ReadingSessionChat));
}
