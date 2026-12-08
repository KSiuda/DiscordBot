using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;

namespace OazaBot.Features.DailyQuestions;

// Discord authorization and channel selection remain at the command boundary.
internal sealed class DailyQuestionFeature(DiscordSocketClient client, BotSettings settings, CommunityStore store, ILogger logger)
{
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");

    public string List() => store.Read(d => string.Join("\n", d.Questions.Select((q, i) => $"{i + 1}. {q}")));

    public async Task<string> AddAsync(ulong actor, string question)
    {
        await store.ChangeAuditedAsync(actor, "Dodano pytanie dnia", "pula", d =>
        {
            if (d.Questions.Count >= 100)
                throw new ArgumentException("Limit 100 pytań.");
            d.Questions.Add(question);
            return true;
        });
        return "Dodano pytanie.";
    }

    public async Task<string> RemoveAsync(ulong actor, int number)
    {
        return await store.ChangeAuditedAsync(actor, "Usunięto pytanie dnia", "pula", d =>
        {
            var i = number - 1;
            if (i < 0 || i >= d.Questions.Count)
                return false;
            d.Questions.RemoveAt(i);
            d.NextQuestion = 0;
            return true;
        }) ? "Usunięto." : "Nie znaleziono.";
    }

    public async Task<string> DisableAsync(ulong actor)
    {
        await store.ChangeAuditedAsync<DailySettings?>(actor, "Wyłączono pytanie dnia", "harmonogram", d => d.Daily = null);
        return "Wyłączono.";
    }

    public async Task<string> ConfigureAsync(ulong actor, ulong channel, string time)
    {
        if (!CommunityRules.TryTime(time, out _))
            throw new ArgumentException("Podaj godzinę HH:mm.");
        await store.ChangeAuditedAsync(actor, "Ustawiono pytanie dnia", channel.ToString(), d => d.Daily = new DailySettings(channel, time, d.Daily?.LastDate ?? "", d.Daily?.PublicationRevision ?? 0));
        return $"Pytanie dnia: <#{channel}>, {time} (Europe/Warsaw). Dodaj pytania do puli.";
    }

    public async Task<string> PublishNowAsync(SocketGuildUser user)
    {
        var schedule = store.DailySchedule();
        if (schedule.Settings is not { } daily || schedule.Questions.Length == 0)
            throw new ArgumentException("Ustaw kanał i dodaj pytania.");
        var channel = user.Guild.GetTextChannel(daily.Channel);
        if (channel is null || !user.GetPermissions(channel).ViewChannel || !user.Guild.CurrentUser.GetPermissions(channel).SendMessages)
            throw new ArgumentException("Kanał niedostępny.");

        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw);
        var question = await store.ChangeAsync(d => CommunityRules.ReserveDailyQuestion(d, daily, schedule.Questions, schedule.Next, local, manual: true));
        if (question is null)
            throw new ArgumentException("Harmonogram lub pula pytań zmieniły się. Otwórz panel ponownie.");

        try
        {
            await channel.SendMessageAsync("❓ **Pytanie dnia**\n" + question, allowedMentions: AllowedMentions.None);
            return "Opublikowano pytanie.";
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Manual daily question delivery could not be confirmed");
            return "Nie potwierdzono publikacji. Sprawdź kanał przed kolejną wysyłką; pytanie zostało już zarezerwowane.";
        }
    }

    public async Task PublishScheduledAsync(DateTimeOffset now, CancellationToken ct)
    {
        var local = TimeZoneInfo.ConvertTime(now, Warsaw);
        var schedule = store.DailySchedule();
        var daily = schedule.Settings;
        if (daily is not null && schedule.Questions.Length > 0 && CommunityRules.DailyDue(daily, local) &&
            client.GetChannel(daily.Channel) is SocketTextChannel channel && channel.Guild.Id == settings.GuildId &&
            channel.Guild.CurrentUser.GetPermissions(channel).SendMessages)
        {
            var question = await store.ChangeAsync(d => CommunityRules.ReserveDailyQuestion(d, daily, schedule.Questions, schedule.Next, local, manual: false), ct);
            if (question is not null)
            {
                try
                {
                    await channel.SendMessageAsync("❓ **Pytanie dnia**\n" + question, allowedMentions: AllowedMentions.None);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Scheduled daily question delivery could not be confirmed; no explicit retry");
                }
            }
        }
    }
}
