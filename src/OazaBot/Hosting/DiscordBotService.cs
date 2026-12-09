using System.Threading.Channels;
using Discord;
using Discord.WebSocket;
using OazaBot.Features.AutoThreads;
using OazaBot.Infrastructure;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.Features.Library.Interactions;
namespace OazaBot.Hosting;

public sealed class DiscordBotService(DiscordSocketClient client, BotSettings settings, GuildRuntimeRegistry registry, InteractionDispatcher dispatcher, ILogger<DiscordBotService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var stopAdmission = stoppingToken.Register(dispatcher.StopAdmission);
        client.Log += LogAsync;
        client.MessageReceived += OnMessageAsync;
        client.SlashCommandExecuted += OnCommandAsync;
        client.MessageCommandExecuted += OnMessageCommandAsync;
        client.SelectMenuExecuted += OnSelectAsync;
        client.ButtonExecuted += OnSelectAsync;
        client.ModalSubmitted += OnModalAsync;
        try
        {
            await registry.InitializeAsync(logger, stoppingToken);
            await StartupRetry.RunAsync(async ct =>
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await client.LoginAsync(TokenType.Bot, settings.Token);
                    await client.StartAsync();
                    return true;
                }
                catch { try { await client.StopAsync(); } catch { } try { await client.LogoutAsync(); } catch { } throw; }
            }, logger, "Discord", stoppingToken);
            await SuperviseAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            dispatcher.StopAdmission();
            foreach (var g in registry.All)
                g.State.CommandsRegistered = false;
            client.MessageReceived -= OnMessageAsync;
            client.SlashCommandExecuted -= OnCommandAsync;
            client.MessageCommandExecuted -= OnMessageCommandAsync;
            client.SelectMenuExecuted -= OnSelectAsync;
            client.ButtonExecuted -= OnSelectAsync;
            client.ModalSubmitted -= OnModalAsync;
            foreach (var g in registry.All)
                g.ThreadQueue.Writer.TryComplete();
            await dispatcher.DrainAsync(TimeSpan.FromSeconds(15));
            try
            {
                await client.StopAsync();
            }
            finally { await client.LogoutAsync(); client.Log -= LogAsync; }
        }
    }
    private async Task SuperviseAsync(CancellationToken stoppingToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var ct = lifetime.Token;
        var running = new Dictionary<ulong, (Task Registration, Task Workers)>();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                foreach (var g in registry.All)
                {
                    var id = g.Settings.GuildId;
                    if (!running.ContainsKey(id))
                        running.Add(id, (RegisterAsync(g, ct), RunGuildWorkersAsync(g, ct)));
                }
                // Unexpected registration faults are process-level errors, not silently abandoned tasks.
                foreach (var task in running.Values.SelectMany(x => new[] { x.Registration, x.Workers }))
                    if (task.IsCompleted && !ct.IsCancellationRequested)
                    {
                        await task;
                        throw new InvalidOperationException("Guild supervisor terminated unexpectedly.");
                    }
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
        finally
        {
            dispatcher.StopAdmission();
            foreach (var g in registry.All)
                g.Lifecycle.StopAdmission();
            lifetime.Cancel();
            try
            {
                await Task.WhenAll(running.Values.SelectMany(x => new[] { x.Registration, x.Workers }));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }
    }
    private async Task RunGuildWorkersAsync(GuildRuntime g, CancellationToken ct)
    {
        bool Available() => client.ConnectionState == ConnectionState.Connected && client.GetGuild(g.Settings.GuildId) is not null;
        while (!ct.IsCancellationRequested)
        {
            if (!Available() || !g.Lifecycle.TryStart())
            {
                await Task.Delay(1000, ct);
                continue;
            }
            using var worker = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var tasks = new[] { ConsumeAsync(g, worker.Token), g.Community.RunSchedulerAsync(worker.Token), g.Community.RunClubSchedulerAsync(worker.Token), g.Social.RunContestSchedulerAsync(client, worker.Token) };
            try
            {
                while (g.Lifecycle.Accepting && g.Lifecycle.Desired && Available() && !ct.IsCancellationRequested && !tasks.Any(t => t.IsCompleted))
                    await Task.Delay(250, ct);
            }
            finally
            {
                g.Lifecycle.StopAdmission();
                worker.Cancel();
                try
                {
                    await Task.WhenAll(tasks);
                }
                catch (OperationCanceledException) when (worker.IsCancellationRequested) { }
                catch (Exception ex) { logger.LogError(ex, "Guild worker stopped for {GuildId}", g.Settings.GuildId); }
                while (g.ThreadQueue.Reader.TryRead(out _))
                {
                }
                // Do not reopen admission until all previously admitted module operations have finished.
                await g.Lifecycle.FinishAsync(ct);
            }
            await Task.Delay(1000, ct);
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
        if (message.Channel is SocketTextChannel channel && registry.Find(channel.Guild.Id) is { } g && g.AutoThreads.ShouldHandle(message))
        {
            var generation = g.Lifecycle.Generation;
            if (!g.ThreadQueue.Writer.TryWrite(async () => { using var lease = g.Lifecycle.TryEnter(generation); if (lease is not null) await g.AutoThreads.HandleAsync(message); }))
                logger.LogWarning("Thread queue full for guild {GuildId}; skipped message {MessageId}", channel.Guild.Id, message.Id);
        }
        return Task.CompletedTask;
    }
    private Task OnSelectAsync(SocketMessageComponent component)
    {
        var id = component.Data.CustomId;
        if (id.StartsWith("remdm:", StringComparison.Ordinal) || id.StartsWith("clubdm:", StringComparison.Ordinal))
        {
            if (component.GuildId is null && registry.FindDm(id) is { } dm)
                return DispatchScoped(dm, component, () => dm.Community.HandleDmAsync(component));
            return RejectGuild(component);
        }
        var g = id.StartsWith("privacy:", StringComparison.Ordinal) ? registry.FindRetained(component.GuildId) : registry.Find(component.GuildId);
        if (g is null)
            return RejectGuild(component);
        if (id.StartsWith("privacy:", StringComparison.Ordinal))
            return DispatchScoped(g, component, () => g.Privacy.HandleAsync(component));
        if (id.StartsWith("access:", StringComparison.Ordinal))
            return DispatchScoped(g, component, () => g.Access.HandleAsync(component));
        if (id.StartsWith("postcard:", StringComparison.Ordinal))
            return DispatchScoped(g, component, () => Guard(g, component, new(true, Feature.Library), () => g.Panels.OpenPublicPostCardAsync(component)));
        if (id.StartsWith("clubvote:", StringComparison.Ordinal))
            return DispatchScoped(g, component, () => Guard(g, component, new(true, Feature.BookClub), () => g.Community.HandleVoteMenuAsync(component)));
        if (id.StartsWith("catalog:", StringComparison.Ordinal))
            return DispatchScoped(g, component, () => g.Catalog.HandleComponentAsync(component), id.Contains(":editions-") || id.EndsWith(":import-confirm"));
        if (id.StartsWith("social:", StringComparison.Ordinal))
            return DispatchScoped(g, component, () => g.Social.HandleAsync(component), id.Contains(":graphic.") || id.Contains(":stat.") || id.Contains(":trends.") || id.Contains(":common") || id.Contains(":journal") || id.Contains(":jpub.") || id.Contains(":chronicle.") || id.Contains(":challengeselect") || id.Contains(":challengejoin.") || id.Contains(":challengeleave.") || id.Contains(":contest"));
        if (id.StartsWith("panel:", StringComparison.Ordinal))
            return DispatchScoped(g, component, () => Guard(g, component, FeatureAccessService.PanelAccess(id), () => g.Panels.HandleComponentAsync(component)));
        return Task.CompletedTask;
    }
    private Task OnModalAsync(SocketModal modal)
    {
        var id = modal.Data.CustomId;
        var g = id.StartsWith("privacy:", StringComparison.Ordinal) ? registry.FindRetained(modal.GuildId) : registry.Find(modal.GuildId);
        if (g is null)
            return RejectGuild(modal);
        if (id.StartsWith("privacy:", StringComparison.Ordinal))
            return DispatchScoped(g, modal, () => g.Privacy.HandleModalAsync(modal));
        if (id.StartsWith("access:", StringComparison.Ordinal))
            return DispatchScoped(g, modal, () => g.Access.HandleModalAsync(modal));
        if (id.StartsWith("social:", StringComparison.Ordinal))
            return DispatchScoped(g, modal, () => g.Social.HandleModalAsync(modal));
        return id.StartsWith("panel:", StringComparison.Ordinal) ? DispatchScoped(g, modal, () => Guard(g, modal, FeatureAccessService.PanelAccess(id), () => g.Panels.HandleModalAsync(modal)), id.Contains(":ux.search.") || id.EndsWith(":ux.import")) : Task.CompletedTask;
    }
    private Task DispatchScoped(GuildRuntime g, SocketInteraction i, Func<Task> handler, bool external = false)
    {
        var generation = g.Lifecycle.Generation;
        return dispatcher.DispatchAsync(i, async () =>
        {
            var privacy = i is SocketSlashCommand slash && slash.Data.Name is ("prywatnosc" or "moje-dane") || i is SocketMessageComponent pc && pc.Data.CustomId.StartsWith("privacy:", StringComparison.Ordinal) || i is SocketModal pm && pm.Data.CustomId.StartsWith("privacy:", StringComparison.Ordinal);
            using var lease = privacy ? null : g.Lifecycle.TryEnter(generation);
            if (!privacy && lease is null)
            {
                await i.RespondAsync("Serwer jest nieaktywny lub w trakcie uruchamiania. Prywatność: /prywatnosc.", ephemeral: i.GuildId is not null, allowedMentions: AllowedMentions.None);
                return;
            }
            if (g.Erasure.Pending(i.User.Id) && !privacy)
            {
                await i.RespondAsync("Usunięcie danych wymaga ponowienia. Skontaktuj się z operatorem.", ephemeral: i.GuildId is not null);
                return;
            }
            ulong? origin = i switch
            {
                SocketMessageComponent c => c.Message?.Id,
                SocketModal m => m.Message?.Id,
                _ => i.Id
            };
            // A public vote card is a new deliberate vote, not an old personal draft.
            if (i is SocketMessageComponent vote && (vote.Data.CustomId.StartsWith("clubvote:", StringComparison.Ordinal) || vote.Data.CustomId.StartsWith("postcard:", StringComparison.Ordinal)))
                origin = i.Id;
            if (!g.Store.AllowsPersonalInteraction(i.User.Id, origin))
            {
                await i.RespondAsync("Ten panel pochodzi sprzed usunięcia danych. Otwórz nowy przez /oaza.", ephemeral: i.GuildId is not null, allowedMentions: AllowedMentions.None);
                return;
            }
            await handler();
        }, external);
    }
    private async Task RejectGuild(SocketInteraction interaction)
    {
        try
        {
            await interaction.RespondAsync("Bot nie jest skonfigurowany dla tego serwera.", ephemeral: interaction.GuildId is not null);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Could not reject unknown guild"); }
    }
    private async Task ConsumeAsync(GuildRuntime g, CancellationToken ct)
    {
        await foreach (var work in g.ThreadQueue.Reader.ReadAllAsync(ct))
            try
            {
                await work();
            }
            catch (Exception ex) { logger.LogError(ex, "Queued Discord operation failed for {GuildId}", g.Settings.GuildId); }
    }
    private async Task RegisterAsync(GuildRuntime g, CancellationToken ct)
    {
        string? applied = null;
        while (!ct.IsCancellationRequested)
        {
            var guild = client.GetGuild(g.Settings.GuildId);
            if (guild is null || client.ConnectionState != ConnectionState.Connected)
            {
                g.State.CommandsRegistered = false;
                applied = null;
            }
            if (client.ConnectionState == ConnectionState.Connected && guild is not null)
            {
                try
                {
                    var command = AutoThreadCommand();
                    var policy = g.Store.ReadAccess();
                    var integrations = g.Store.ReadIntegrations();
                    var enabled = g.Lifecycle.Desired;
                    CommandAudience Audience(string name) => GuildEnrollmentCommandRules.Audience(enabled, name, policy, integrations, (slot, id) => ServerIntegrationService.Inspect(guild, slot, id).Exists);
                    var slash = new[] { command }.Concat(CommunityFeature.Commands()).Concat(PanelFeature.Commands()).Concat(CatalogFeature.Commands()).Concat(SocialFeature.Commands()).Append(AccessPanel.Command()).Append(PrivacyFeature.Command()).Append(PrivacyFeature.PanelCommand()).Select(b => (Builder: b, Audience: Audience(b.Name))).Where(x => x.Audience != CommandAudience.Hidden).ToArray();
                    var messages = new[] { PanelFeature.ConnectedBookCommand(), PanelFeature.ConnectMessageCommand(), PanelFeature.ViewConnectedBookCommand(), PanelFeature.PublishConnectedBookCommand() }.Select(b => (Builder: b, Audience: Audience(b.Name))).Where(x => x.Audience != CommandAudience.Hidden).ToArray();
                    var fingerprint = string.Join("|", slash.Select(x => "s:" + x.Builder.Name + ":" + x.Audience).Concat(messages.Select(x => "m:" + x.Builder.Name + ":" + x.Audience)).Order(StringComparer.Ordinal));
                    if (applied != fingerprint || !g.State.CommandsRegistered)
                    {
                        g.State.CommandsRegistered = false;
                        var commands = new List<ApplicationCommandProperties>();
                        foreach (var x in slash)
                        {
                            if (x.Audience == CommandAudience.Administration)
                                x.Builder.WithDefaultMemberPermissions(GuildPermission.ManageGuild);
                            commands.Add(x.Builder.Build());
                        }
                        foreach (var x in messages)
                        {
                            if (x.Audience == CommandAudience.Administration)
                                x.Builder.WithDefaultMemberPermissions(GuildPermission.ManageGuild);
                            commands.Add(x.Builder.Build());
                        }
                        await guild.BulkOverwriteApplicationCommandAsync(commands.ToArray());
                        applied = fingerprint;
                        g.State.CommandsRegistered = enabled == g.Lifecycle.Desired;
                        logger.LogInformation("Synchronized {Count} application commands in guild {GuildId}", commands.Count, guild.Id);
                    }
                }
                catch (Exception ex) { logger.LogError(ex, "Command registration failed; will retry"); }
            }
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
        }
    }
    private Task OnMessageCommandAsync(SocketMessageCommand command)
    {
        if (command.Data.Name is not (PanelFeature.LinkMessageCommand or PanelFeature.LinkReferenceMessageCommand or PanelFeature.ViewBookMessageCommand or PanelFeature.PublishPostCardCommand))
            return Task.CompletedTask;
        var g = registry.Find(command.GuildId);
        if (g is null)
            return RejectGuild(command);
        return DispatchScoped(g, command, () => Guard(g, command, new(true, Feature.Library), () => command.Data.Name switch { PanelFeature.LinkMessageCommand => g.Panels.OpenConnectedPostAsync(command), PanelFeature.LinkReferenceMessageCommand => g.Panels.OpenMessageReferenceAsync(command), PanelFeature.PublishPostCardCommand => g.Panels.OpenPostCardPublishAsync(command), _ => g.Panels.OpenReadablePostAsync(command) }));
    }
    private Task OnCommandAsync(SocketSlashCommand command)
    {
        var g = command.Data.Name is ("prywatnosc" or "moje-dane") ? registry.FindRetained(command.GuildId) : registry.Find(command.GuildId);
        if (g is null)
            return RejectGuild(command);
        if (command.Data.Name == "prywatnosc")
            return DispatchScoped(g, command, () => g.Privacy.OpenAsync(command));
        if (command.Data.Name == "moje-dane")
            return DispatchScoped(g, command, () => g.Privacy.ExportAsync(command), true);
        if (command.Data.Name == "uprawnienia")
            return DispatchScoped(g, command, () => g.Access.OpenAsync(command));
        if (SocialFeature.IsCommand(command.Data.Name))
            return DispatchScoped(g, command, () => g.Social.OpenAsync(command), command.Data.Name is "konkursy" or "statystyki-oazy");
        if (CatalogFeature.IsCommand(command.Data.Name))
            return DispatchScoped(g, command, () => g.Catalog.HandleCommandAsync(command), true);
        if (PanelFeature.IsCommand(command.Data.Name))
            return DispatchScoped(g, command, () => Guard(g, command, FeatureAccessService.CommandAccess(command.Data.Name), () => g.Panels.OpenAsync(command)));
        if (command.Data.Name == "autothread")
            return DispatchScoped(g, command, () => Guard(g, command, FeatureAccessService.CommandAccess(command.Data.Name), () => HandleCommandAsync(g, command)));
        if (CommunityFeature.IsCommand(command.Data.Name))
            return DispatchScoped(g, command, () => Guard(g, command, FeatureAccessService.CommandAccess(command.Data.Name), () => g.Community.HandleCommandAsync(command)));
        return Task.CompletedTask;
    }
    private async Task Guard(GuildRuntime g, SocketInteraction i, OperationAccess operation, Func<Task> next)
    {
        var member = i.User as IGuildUser;
        var decision = member is null || i.GuildId != g.Settings.GuildId ? new AccessDecision(false, "Brak dostępu.") : FeatureAccessService.Authorize(g.Store.ReadAccess(), operation, member.RoleIds, FeatureAccessService.IsAdmin(member), g.Store.ReadIntegrations().Get(IntegrationSlot.ClubOrganizerRole));
        if (decision.Allowed && member is SocketGuildUser u)
        {
            bool home = i is SocketSlashCommand slash && slash.Data.Name is ("oaza" or "pomoc") ||
                i is SocketMessageComponent component && component.Data.CustomId.Split(':') is { Length: 4 } parts && parts[2] == "nav" && parts[3] is ("home" or "help");
            if (home && !FeatureDependencies.Home(g.Store.ReadAccess(), g.Store.ReadIntegrations(), u))
                decision = new(false, "Brak dostępnych modułów. Prywatność: /prywatnosc; administracja: /administracja.");
        }
        if (!decision.Allowed)
        {
            await i.RespondAsync(decision.Message, ephemeral: true, allowedMentions: AllowedMentions.None);
            return;
        }
        await next();
    }
    private async Task HandleCommandAsync(GuildRuntime g, SocketSlashCommand command)
    {
        try
        {
            if (command.GuildId != g.Settings.GuildId || command.User is not SocketGuildUser user ||
                !user.GuildPermissions.ManageGuild)
            {
                await command.RespondAsync("Brak uprawnień do konfiguracji bota.", ephemeral: true);
                return;
            }
            await InteractionTelemetry.ObserveAsync(command, command.DeferAsync(ephemeral: true));
            var action = command.Data.Options.Single();
            if (action.Name == "settings")
            {
                await g.Community.ConfigureThreadAsync(command, action);
                return;
            }
            if (action.Name == "list")
            {
                var ids = g.Channels.List();
                var lines = ids.Select(id => $"<#{id}>").ToArray();
                if (lines.Length == 0)
                    await command.FollowupAsync("Nie skonfigurowano kanałów.", ephemeral: true);
                else
                    foreach (var chunk in lines.Chunk(60))
                        await command.FollowupAsync(string.Join("\n", chunk), ephemeral: true, allowedMentions: AllowedMentions.None);
                return;
            }
            if (action.Name is not ("enable" or "disable") ||
                action.Options.SingleOrDefault()?.Value is not SocketTextChannel channel ||
                channel.GetType() != typeof(SocketTextChannel) || channel.Guild.Id != g.Settings.GuildId)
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
            var changed = await g.Channels.SetAsync(channel.Id, enabled, actor: user.Id);
            if (changed && !g.Channels.HasSharedStorage)
                await g.Store.ChangeAsync(d => { CommunityStore.RecordAdmin(d, user.Id, enabled ? "Włączono automatyczne wątki" : "Wyłączono automatyczne wątki", channel.Id.ToString()); return true; });
            await command.FollowupAsync(changed
                ? $"Automatyczne wątki {(enabled ? "włączone" : "wyłączone")} na <#{channel.Id}>."
                : "Konfiguracja już jest ustawiona w ten sposób.", ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Slash command failed");
            try
            {
                if (command.HasResponded)
                    await command.FollowupAsync("Nie udało się wykonać komendy. Sprawdź logi bota.", ephemeral: true);
                else
                    await command.RespondAsync("Nie udało się wykonać komendy.", ephemeral: true);
            }
            catch (Exception replyError) { logger.LogWarning(replyError, "Could not reply to command"); }
        }
    }
    internal static SlashCommandBuilder AutoThreadCommand()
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
        return command;
    }
}
