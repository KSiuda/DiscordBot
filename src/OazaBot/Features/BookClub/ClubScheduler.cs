using Discord;
using Discord.WebSocket;
using OazaBot.Features.BookClub.Publication;
using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub;

// One worker per guild generation; shares publishers with manual operations.
internal sealed class ClubScheduler(DiscordSocketClient client, BotSettings settings, CommunityStore store,
    ILogger logger, PersonalOperationGate? operations, ErasureLedger? ledger,
    ClubCardPublisher cards, ClubNoticePublisher notices)
{
    private static string Clip(string value, int max) => value.Length <= max ? value : value[..(char.IsHighSurrogate(value[max - 1]) ? max - 1 : max)];

    private async Task NotifyClubAsync(DateTimeOffset now, CancellationToken ct)
    {
        var snapshot = store.ClubDelivery(now);
        if (snapshot is null)
            return;
        var guild = client.GetGuild(settings.GuildId);
        if (guild is null)
            return;
        if (snapshot.NeedsEnqueue)
            await store.ChangeAsync(d => ClubNotificationRules.Enqueue(d, snapshot.RoundId, now));
        var pending = store.PendingClub(now, 50);
        await Parallel.ForEachAsync(pending, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (job, token) =>
        {
            using var lease = operations?.TryEnter(job.Owner);
            if (operations is not null && lease is null || ledger?.HasPending(settings.GuildId, job.Owner, store) == true || !store.ClubJobCurrent(job, DateTimeOffset.UtcNow))
                return;
            bool sent = false;
            bool memberMissing = false;
            try
            {
                if (await client.Rest.GetGuildUserAsync(settings.GuildId, job.Owner) is not { } member || !FeatureAccessService.Evaluate(store.ReadAccess(), Feature.BookClub, (IGuildUser)member).Allowed)
                {
                    memberMissing = true;
                }
                else
                {
                    var buttons = new ComponentBuilder();
                    int row = 0;
                    foreach (var group in snapshot.Proposals.Chunk(25))
                    {
                        var menu = new SelectMenuBuilder().WithCustomId($"clubdm:{settings.GuildId}:{job.RoundId}:{row}").WithPlaceholder("Wybierz lekturę");
                        foreach (var proposal in group)
                            menu.AddOption(Clip(proposal.Title, 100), proposal.Id.ToString(), Clip(proposal.Author, 100));
                        buttons.WithSelectMenu(menu, row: row++);
                    }
                    buttons.WithButton("Wyłącz powiadomienia", $"clubdm:{settings.GuildId}:{job.RoundId}:unsubscribe", ButtonStyle.Secondary, row: row);
                    await member.SendMessageAsync($"📖 **{guild.Name} • {snapshot.RoundName}**\nGłosowanie klubu książki jest otwarte. Możesz zmienić głos aż do zamknięcia.", components: buttons.Build(), allowedMentions: AllowedMentions.None);
                    sent = true;
                }
            }
            catch (Exception ex) { logger.LogWarning(ex, "Club DM delivery failed, attempt {Attempt}", job.Attempts + 1); }
            await store.ChangeAsync(d => ClubNotificationRules.CompleteAttempt(d, job, sent, memberMissing, DateTimeOffset.UtcNow));
        });
    }
    public async Task RunAsync(CancellationToken ct)
    {
        var nextCardRefresh = DateTimeOffset.MinValue;
        var nextNoticeCheck = DateTimeOffset.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (client.ConnectionState == ConnectionState.Connected)
                {
                    var now = DateTimeOffset.UtcNow;
                    if (now >= nextCardRefresh)
                    {
                        nextCardRefresh = now.AddMinutes(1);
                        if (client.GetGuild(settings.GuildId) is { } guild && store.ReadIntegrations().Club.CanPublish(true) && ClubCardRules.Current(store.ReadIntegrations()) is not null)
                        {
                            try
                            {
                                await cards.PublishAsync(guild, ct: ct);
                            }
                            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                            catch (Exception ex) { logger.LogWarning(ex, "Club card refresh failed"); }
                        }
                    }
                    if (now >= nextNoticeCheck)
                    {
                        nextNoticeCheck = now.AddMinutes(1);
                        if (client.GetGuild(settings.GuildId) is { } noticeGuild && store.Read(d => d.Access.Mode(Feature.BookClub) != AccessMode.Disabled && d.Meeting is { } m && m.BookId == d.CurrentClubBook?.Id && d.Integrations.Get(IntegrationSlot.ClubAnnouncements) != 0 && d.Integrations.PendingClubNotice is null && ClubNoticeRules.Published(d.Integrations, m.EventId, ClubNoticeKind.Reminder) is null && ClubNoticeRules.Due(d.Integrations.Club, m.Start, now)))
                        {
                            try
                            {
                                await notices.PublishAsync(noticeGuild, null, ClubNoticeKind.Reminder, ct);
                            }
                            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                            catch (Exception ex) { logger.LogWarning(ex, "Club meeting reminder failed"); }
                        }
                    }
                    await NotifyClubAsync(now, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Club notification worker failed"); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }
}
