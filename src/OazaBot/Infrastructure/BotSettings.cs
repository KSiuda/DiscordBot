namespace OazaBot.Infrastructure;

public sealed class BotSettings(string token, ulong guildId)
{
    public string Token { get; } = token;
    public ulong GuildId { get; } = guildId;
}
public sealed class BotState
{
    public volatile bool CommandsRegistered;
}
