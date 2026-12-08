using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.Infrastructure;

namespace OazaBot.Features.Reminders;

// Command authorization and channel selection stay at the existing routing boundary.
internal sealed class ReminderFeature(DiscordSocketClient client, BotSettings settings, CommunityStore store,
    ILogger logger, PersonalOperationGate? operations, ErasureLedger? ledger)
{
    public string List(ulong owner, bool group) =>
        store.Read(d => string.Join("\n", d.Reminders.Where(x => group ? x.Channel != 0 : x.Owner == owner && x.Channel == 0)
            .OrderBy(x => x.Due).Take(100).Select(x => $"#{x.Id} <t:{x.Due.ToUnixTimeSeconds()}:F> — {x.Text}{(x.Channel == 0 ? "" : $" (<#{x.Channel}>)")}{(x.RepeatMinutes != 0 ? $" [{CommunityRules.RepeatLabel(x.RepeatMinutes)}]" : "")}")));

    public async Task<string> CancelAsync(ulong owner, int id, bool admin) =>
        await store.ChangeAsync(d => CommunityRules.CancelReminder(d, id, owner, admin))
            ? "Anulowano." : "Nie znaleziono przypomnienia.";

    public async Task<string> AddAsync(ulong owner, ulong channel, DateTimeOffset due, string text, int repeat)
    {
        var id = await store.ChangeAsync(d => CommunityRules.AddReminder(d, owner, channel, due, text, repeat));
        return $"Zapisano #{id}, <t:{due.ToUnixTimeSeconds()}:F> (<t:{due.ToUnixTimeSeconds()}:R>). {(repeat != 0 ? $"Cykl: {CommunityRules.RepeatLabel(repeat)}. " : "")}{(channel == 0 ? "Dostaniesz DM (jeśli masz włączone wiadomości prywatne)." : $"Kanał <#{channel}>.")}";
    }

    public async Task HandleDmAsync(SocketMessageComponent component, string deliveryId, string action)
    {
        var owner = component.User.Id;
        if (!int.TryParse(deliveryId, out var id) || action is not ("done" or "15" or "60" or "1440"))
            throw new ArgumentException("Nieprawidłowa operacja.");
        await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
        if (action != "done")
        {
            var reminderMember = await client.Rest.GetGuildUserAsync(settings.GuildId, owner);
            if (reminderMember is null)
                throw new ArgumentException("Nie jesteś już członkiem serwera.");
            FeatureAccessService.Require(store.ReadAccess(), Feature.Reminders, (IGuildUser)reminderMember);
        }
        var result = await store.ChangeAsync(d =>
        {
            var item = d.ReminderDeliveries.FirstOrDefault(x => x.Id == id && x.Owner == owner && x.Expires > DateTimeOffset.UtcNow);
            if (item is null)
                throw new ArgumentException("Przypomnienie zostało już obsłużone lub wygasło.");
            if (action != "done")
            {
                if (ReleaseAccessRules.SessionId(item.Text, item.ReadingSessionId) is not null)
                    throw new ArgumentException("Przypomnienia Czytanek mają stały termin; nie można ich odkładać.");
                CommunityRules.AddReminder(d, owner, 0, DateTimeOffset.UtcNow.AddMinutes(int.Parse(action)), item.Text);
            }
            d.ReminderDeliveries.Remove(item);
            return action == "done" ? "✓ Wykonane." : $"🔔 Odłożono o {action} min.";
        });
        await component.ModifyOriginalResponseAsync(m => { m.Content = component.Message.Content + "\n\n" + result; m.Components = new ComponentBuilder().Build(); m.AllowedMentions = AllowedMentions.None; });
    }

    public async Task RemoveExpiredDeliveriesAsync(DateTimeOffset now)
    {
        if (store.ExpiredDeliveries(now))
            await store.ChangeAsync(d => d.ReminderDeliveries.RemoveAll(x => x.Expires <= now));
    }

    public Task DeliverDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        var due = store.DueReminders(now, 50);
        return Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (reminder, token) => await DeliverAsync(reminder, now, token));
    }

    private async Task DeliverAsync(Reminder reminder, DateTimeOffset now, CancellationToken token)
    {
        using var lease = operations?.TryEnter(reminder.Owner);
        if (operations is not null && lease is null || ledger?.HasPending(settings.GuildId, reminder.Owner, store) == true || !store.ReminderCurrent(reminder))
            return;
        bool reservationStarted = false;
        try
        {
            var currentPolicy = store.ReadAccess();
            if (currentPolicy.Mode(Feature.Reminders) == AccessMode.Disabled)
                return;
            var guild = client.GetGuild(settings.GuildId) ?? throw new InvalidOperationException("Guild unavailable.");
            IGuildUser? user = reminder.Channel != 0 || currentPolicy.Mode(Feature.Reminders) != AccessMode.Everyone ? await client.Rest.GetGuildUserAsync(settings.GuildId, reminder.Owner) : await ((IGuild)guild).GetUserAsync(reminder.Owner, CacheMode.AllowDownload);
            if (user is null || !FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Reminders, user).Allowed || reminder.Channel != 0 && !FeatureAccessService.IsAdmin(user))
            {
                await store.ChangeAsync(d => { var i = d.Reminders.FindIndex(r => r == reminder); if (i >= 0) d.Reminders[i] = reminder with { Paused = true }; return true; });
                return;
            }
            if (!store.ReminderCurrent(reminder))
                return;
            var sessionId = ReleaseAccessRules.SessionId(reminder.Text, reminder.ReadingSessionId);
            if (sessionId is not null)
            {
                var member = guild.GetUser(reminder.Owner);
                bool Visible(ulong id) => member is not null && guild.GetTextChannel(id) is { } ch && member.GetPermissions(ch).ViewChannel && member.GetPermissions(ch).ReadMessageHistory && guild.CurrentUser.GetPermissions(ch).ViewChannel && guild.CurrentUser.GetPermissions(ch).ReadMessageHistory;
                if (member is null || !FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Reminders, (IGuildUser)member).Allowed || !ReleaseAccessRules.SessionReminderAllowed(store.ReadIntegrations(), sessionId, DateTimeOffset.UtcNow, Visible))
                {
                    await store.ChangeAsync(d => d.Reminders.RemoveAll(x => x == reminder));
                    return;
                }
            }
            // Resolve the destination before consuming the occurrence.
            SocketTextChannel? channel = null;
            if (reminder.Channel != 0)
            {
                channel = client.GetChannel(reminder.Channel) as SocketTextChannel;
                if (channel is null || channel.Guild.Id != settings.GuildId)
                    throw new InvalidOperationException("Channel unavailable.");
            }

            // Commit the schedule advance and DM action together before sending.
            // After this boundary, never retry this occurrence automatically.
            reservationStarted = true;
            var reservation = await store.ChangeAsync(d => CommunityRules.ReserveReminder(d, reminder, now, sessionId), token);
            if (reservation is null)
                return;

            if (channel is null)
            {
                var deliveryId = reservation.DeliveryId;
                var buttons = new ComponentBuilder()
                    .WithButton("Wykonane", $"remdm:{settings.GuildId}:{deliveryId}:done", ButtonStyle.Success);
                if (sessionId is null)
                    buttons.WithButton("Odłóż o 15 min", $"remdm:{settings.GuildId}:{deliveryId}:15", ButtonStyle.Secondary)
                        .WithButton("Odłóż o godzinę", $"remdm:{settings.GuildId}:{deliveryId}:60", ButtonStyle.Secondary)
                        .WithButton("Odłóż o dobę", $"remdm:{settings.GuildId}:{deliveryId}:1440", ButtonStyle.Secondary);

                await user.SendMessageAsync($"🔔 Przypomnienie ({guild.Name}): {reminder.Text}", components: buttons.Build(), allowedMentions: AllowedMentions.None);
            }
            else
            {
                await channel.SendMessageAsync($"🔔 Przypomnienie: {reminder.Text}", allowedMentions: AllowedMentions.None);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (reservationStarted)
            {
                // A send may already have reached Discord. Preserve the DM action
                // and committed schedule; retrying could deliver a duplicate.
                logger.LogWarning(ex, "Reminder {Id} reservation or send did not complete normally; no explicit retry", reminder.Id);
                return;
            }

            logger.LogWarning(ex, "Reminder {Id} preparation failed", reminder.Id);
            await store.ChangeAsync(d =>
            {
                var i = d.Reminders.FindIndex(r => r.Id == reminder.Id);
                if (i < 0 || d.Reminders[i] != reminder)
                    return false;
                if (reminder.Attempts >= 2)
                {
                    var next = CommunityRules.NextReminder(reminder, now);
                    if (next is null)
                        d.Reminders.RemoveAt(i);
                    else
                        d.Reminders[i] = next;
                }
                else
                    d.Reminders[i] = reminder with
                    {
                        Due = now.AddMinutes(5),
                        Attempts = reminder.Attempts + 1
                    };
                return true;
            });
        }
    }
}
