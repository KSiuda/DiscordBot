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
}
