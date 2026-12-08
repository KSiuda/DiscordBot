using Discord.WebSocket;

namespace OazaBot.DiscordTransport.Interactions;

// Shared validation at the Discord interaction boundary.
internal static class GuildInteractionGuards
{
    public static SocketTextChannel RequireTextChannel(ActionArgs sub, string name, SocketGuildUser user, ulong guildId, bool send = true)
    {
        var raw = sub.Get(name);
        var selected = raw as SocketTextChannel ?? (raw is string value && ulong.TryParse(value.Trim().TrimStart('<', '#').TrimEnd('>'), out var id) ? user.Guild.GetTextChannel(id) : null);
        if (selected is not SocketTextChannel ch || ch.GetType() != typeof(SocketTextChannel) || ch.Guild.Id != guildId ||
            !user.GetPermissions(ch).ViewChannel || !ch.Guild.CurrentUser.GetPermissions(ch).ViewChannel ||
            (send && !ch.Guild.CurrentUser.GetPermissions(ch).SendMessages))
            throw new ArgumentException("Wybierz dostępny zwykły kanał tekstowy z odpowiednimi uprawnieniami bota.");
        return ch;
    }
    public static void RequireAdmin(SocketGuildUser user)
    {
        if (!user.GuildPermissions.ManageGuild)
            throw new ArgumentException("Wymagane uprawnienie Zarządzanie serwerem.");
    }
}
