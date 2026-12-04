using System.Threading.Channels;
using Discord;
using Discord.WebSocket;
using OazaBot.Features.AutoThreads;
namespace OazaBot.Infrastructure;
public sealed class DiscordBotService(
    DiscordSocketClient client, BotSettings settings, BotState state, ChannelStore store,
    AutoThreadFeature autoThreads, CommunityFeature community, PanelFeature panels, CatalogFeature catalog, InteractionDispatcher dispatcher, ILogger<DiscordBotService> logger) : BackgroundService
{
    private readonly Channel<Func<Task>> _queue = Channel.CreateBounded<Func<Task>>(new BoundedChannelOptions(512)
    {
        SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait
    });
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        client.Log += LogAsync;
        client.MessageReceived += OnMessageAsync;
        client.SlashCommandExecuted += OnCommandAsync;
        client.SelectMenuExecuted += OnSelectAsync;
        client.ButtonExecuted += OnSelectAsync;
        client.ModalSubmitted += OnModalAsync;
        try
        {
            await client.LoginAsync(TokenType.Bot, settings.Token);
            await client.StartAsync();
            await Task.WhenAll(RegisterAsync(stoppingToken), ConsumeAsync(stoppingToken), community.RunSchedulerAsync(stoppingToken), community.RunClubSchedulerAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            state.CommandsRegistered = false;
            client.MessageReceived -= OnMessageAsync;
            client.SlashCommandExecuted -= OnCommandAsync;
            client.SelectMenuExecuted -= OnSelectAsync;
            client.ButtonExecuted -= OnSelectAsync;
            client.ModalSubmitted -= OnModalAsync;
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
        if (autoThreads.ShouldHandle(message) && !_queue.Writer.TryWrite(() => autoThreads.HandleAsync(message)))
            logger.LogWarning("Thread queue full; skipped message {MessageId}", message.Id);
        return Task.CompletedTask;
    }
    private Task OnSelectAsync(SocketMessageComponent component)
    {
        var id=component.Data.CustomId;
        if(id.StartsWith("remdm:",StringComparison.Ordinal)||id.StartsWith("clubdm:",StringComparison.Ordinal))return dispatcher.DispatchAsync(component,()=>community.HandleDmAsync(component));
        if(id.StartsWith("clubvote:",StringComparison.Ordinal))return dispatcher.DispatchAsync(component,()=>community.HandleVoteMenuAsync(component));
        if(id.StartsWith("catalog:",StringComparison.Ordinal))return dispatcher.DispatchAsync(component,()=>catalog.HandleComponentAsync(component),id.Contains(":editions-")||id.EndsWith(":import-confirm"));
        if(id.StartsWith("panel:",StringComparison.Ordinal))return dispatcher.DispatchAsync(component,()=>panels.HandleComponentAsync(component));
        return Task.CompletedTask;
    }
    private Task OnModalAsync(SocketModal modal)
    {
        var id=modal.Data.CustomId;
        return id.StartsWith("panel:",StringComparison.Ordinal)?dispatcher.DispatchAsync(modal,()=>panels.HandleModalAsync(modal),id.Contains(":ux.search.")||id.EndsWith(":ux.import")):Task.CompletedTask;
    }
    private async Task ConsumeAsync(CancellationToken ct)
    {
        await foreach (var work in _queue.Reader.ReadAllAsync(ct))
        {
            try { await work(); }
            catch (Exception ex) { logger.LogError(ex, "Queued Discord operation failed"); }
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
                    command.AddOption(CommunityFeature.ThreadSettingsCommand());
                    await guild.BulkOverwriteApplicationCommandAsync(new ApplicationCommandProperties[]{command.Build()}
                        .Concat(CommunityFeature.Commands().Select(extra=>(ApplicationCommandProperties)extra.Build()))
                        .Concat(PanelFeature.Commands().Select(extra=>(ApplicationCommandProperties)extra.Build()))
                        .Concat(CatalogFeature.Commands().Select(extra=>(ApplicationCommandProperties)extra.Build())).ToArray());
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
        if(CatalogFeature.IsCommand(command.Data.Name))return dispatcher.DispatchAsync(command,()=>catalog.HandleCommandAsync(command),true);
        if(PanelFeature.IsCommand(command.Data.Name))return dispatcher.DispatchAsync(command,()=>panels.OpenAsync(command));
        if(command.Data.Name=="autothread")return dispatcher.DispatchAsync(command,()=>HandleCommandAsync(command));
        if(CommunityFeature.IsCommand(command.Data.Name))return dispatcher.DispatchAsync(command,()=>community.HandleCommandAsync(command));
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
            await InteractionTelemetry.ObserveAsync(command,command.DeferAsync(ephemeral: true));
            var action = command.Data.Options.Single();
            if (action.Name == "settings")
            {
                await community.ConfigureThreadAsync(command, action);
                return;
            }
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