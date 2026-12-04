using System.Threading.Channels;
using Discord;
using Discord.WebSocket;
using OazaBot.Features.AutoThreads;
namespace OazaBot.Infrastructure;
public sealed class DiscordBotService(
    DiscordSocketClient client, BotSettings settings, BotState state, ChannelStore store,
    AutoThreadFeature autoThreads, ILogger<DiscordBotService> logger) : BackgroundService
{
    private readonly Channel<SocketMessage> _queue = Channel.CreateBounded<SocketMessage>(new BoundedChannelOptions(512)
    {
        SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait
    });
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        client.Log += LogAsync;
        client.MessageReceived += OnMessageAsync;
        client.SlashCommandExecuted += OnCommandAsync;
        try
        {
            await client.LoginAsync(TokenType.Bot, settings.Token);
            await client.StartAsync();
            await Task.WhenAll(RegisterAsync(stoppingToken), ConsumeAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            state.CommandsRegistered = false;
            client.MessageReceived -= OnMessageAsync;
            client.SlashCommandExecuted -= OnCommandAsync;
            _queue.Writer.TryComplete();
            try { await client.StopAsync(); }
            finally { await client.LogoutAsync(); client.Log -= LogAsync; }
        }
    }
    private Task LogAsync(LogMessage message)
    {
        var level = message.Severity switch
        {
            LogSeverity.Critical => LogLevel.Critical,
            LogSeverity.Error => LogLevel.Error,
            LogSeverity.Warning => LogLevel.Warning,
            LogSeverity.Info => LogLevel.Information,
            _ => LogLevel.Debug
        };
        logger.Log(level, message.Exception, "Discord: {Source} {Message}", message.Source, message.Message);
        return Task.CompletedTask;
    }
    private Task OnMessageAsync(SocketMessage message)
    {
        if (autoThreads.ShouldHandle(message) && !_queue.Writer.TryWrite(message))
            logger.LogWarning("Thread queue full; skipped message {MessageId}", message.Id);
        return Task.CompletedTask;
    }
    private async Task ConsumeAsync(CancellationToken ct)
    {
        await foreach (var message in _queue.Reader.ReadAllAsync(ct))
        {
            try { await autoThreads.HandleAsync(message); }
            catch (Exception ex) { logger.LogError(ex, "Auto-thread failed for {MessageId}", message.Id); }
        }
    }
    private async Task RegisterAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var guild = client.GetGuild(settings.GuildId);
            if (client.ConnectionState == ConnectionState.Connected && guild is not null && !state.CommandsRegistered)
            {
                try
                {
                    var command = new SlashCommandBuilder().WithName("autothread")
                        .WithDescription("Konfiguracja automatycznych wątków")
                        .WithDefaultMemberPermissions(GuildPermission.ManageGuild);
                    foreach (var action in new[] { "enable", "disable" })
                        command.AddOption(new SlashCommandOptionBuilder().WithName(action)
                            .WithDescription(action == "enable" ? "Włącz na kanale" : "Wyłącz na kanale")
                            .WithType(ApplicationCommandOptionType.SubCommand)
                            .AddOption(new SlashCommandOptionBuilder().WithName("kanal")
                                .WithDescription("Kanał tekstowy").WithType(ApplicationCommandOptionType.Channel)
                                .WithRequired(true)));
                    command.AddOption(new SlashCommandOptionBuilder().WithName("list")
                        .WithDescription("Pokaż aktywne kanały").WithType(ApplicationCommandOptionType.SubCommand));
                    await guild.CreateApplicationCommandAsync(command.Build());
                    state.CommandsRegistered = true;
                    logger.LogInformation("Registered /autothread in guild {GuildId}", guild.Id);
                }
                catch (Exception ex) { logger.LogError(ex, "Command registration failed; will retry"); }
            }
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
        }
    }
    private Task OnCommandAsync(SocketSlashCommand command)
    {
        if (command.Data.Name == "autothread")
            _ = Task.Run(() => HandleCommandAsync(command));
        return Task.CompletedTask;
    }
    private async Task HandleCommandAsync(SocketSlashCommand command)
    {
        try
        {
            if (command.GuildId != settings.GuildId || command.User is not SocketGuildUser user ||
                !user.GuildPermissions.ManageGuild)
            {
                await command.RespondAsync("Brak uprawnień do konfiguracji bota.", ephemeral: true);
                return;
            }
            await command.DeferAsync(ephemeral: true);
            var action = command.Data.Options.Single();
            if (action.Name == "list")
            {
                var ids = store.List();
                var lines = ids.Select(id => $"<#{id}>").ToArray();
                if (lines.Length == 0) await command.FollowupAsync("Nie skonfigurowano kanałów.", ephemeral: true);
                else foreach (var chunk in lines.Chunk(60))
                    await command.FollowupAsync(string.Join("\n", chunk), ephemeral: true, allowedMentions: AllowedMentions.None);
                return;
            }
            if (action.Name is not ("enable" or "disable") ||
                action.Options.SingleOrDefault()?.Value is not SocketTextChannel channel ||
                channel.GetType() != typeof(SocketTextChannel) || channel.Guild.Id != settings.GuildId)
            {
                await command.FollowupAsync("Wybierz zwykły kanał tekstowy tego serwera.", ephemeral: true);
                return;
            }
            var enabled = action.Name == "enable";
            if (enabled)
            {
                var permissions = channel.Guild.CurrentUser.GetPermissions(channel);
                if (!permissions.ViewChannel || !permissions.CreatePublicThreads || !permissions.SendMessages || !permissions.ReadMessageHistory)
                {
                    await command.FollowupAsync("Bot potrzebuje View Channel, Create Public Threads, Send Messages i Read Message History.", ephemeral: true);
                    return;
                }
            }
            var changed = await store.SetAsync(channel.Id, enabled);
            await command.FollowupAsync(changed
                ? $"Automatyczne wątki {(enabled ? "włączone" : "wyłączone")} na <#{channel.Id}>."
                : "Konfiguracja już jest ustawiona w ten sposób.", ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Slash command failed");
            try
            {
                if (command.HasResponded) await command.FollowupAsync("Nie udało się wykonać komendy. Sprawdź logi bota.", ephemeral: true);
                else await command.RespondAsync("Nie udało się wykonać komendy.", ephemeral: true);
            }
            catch (Exception replyError) { logger.LogWarning(replyError, "Could not reply to command"); }
        }
    }
}