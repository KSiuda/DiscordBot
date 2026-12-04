using Discord;
using Discord.Net;
using Discord.WebSocket;
using OazaBot.Infrastructure;
namespace OazaBot.Features.AutoThreads;
public sealed class AutoThreadFeature(ChannelStore store, BotSettings settings, ILogger<AutoThreadFeature> logger)
{
    public bool ShouldHandle(SocketMessage message) =>
        message is SocketUserMessage && message.Source == MessageSource.User &&
        !message.Author.IsBot && message.Type == MessageType.Default &&
        message.Channel is SocketTextChannel channel && channel.GetType() == typeof(SocketTextChannel) &&
        channel.Guild.Id == settings.GuildId && store.Contains(channel.Id);
    public async Task HandleAsync(SocketMessage message)
    {
        if (!ShouldHandle(message) || message.Channel is not SocketTextChannel channel) return;
        try
        {
            if (channel.Guild.GetThreadChannel(message.Id) is not null) return;
            await channel.CreateThreadAsync(ThreadName(message.Author.Username),
                ThreadType.PublicThread, ThreadArchiveDuration.OneDay, message);
            logger.LogInformation("Created thread for message {MessageId}", message.Id);
        }
        catch (HttpException ex) when ((int?)ex.DiscordCode == 160004)
        {
            logger.LogDebug("Thread already exists for {MessageId}", message.Id);
        }
    }
    public static string ThreadName(string username) => $"Dyskusja – {username}";
}