using Discord;
using Discord.WebSocket;
using System.Net;
using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub.Publication;

public enum ClubNoticeKind
{
    Announcement, Reminder
}
public sealed record ClubNoticeReservation(string Token, ulong GuildId, ulong ChannelId, int BookId, ulong EventId, DateTimeOffset Start, ClubNoticeKind Kind)
{
    public string Key => $"meeting-{EventId}-{Kind}";
    public string Marker => $"OazaBot • {Kind} • {Token}";
}
public static class ClubNoticeRules
{
    public static string Key(ulong eventId, ClubNoticeKind kind) => $"meeting-{eventId}-{kind}";
    public static PublishedCardRef? Published(ServerIntegrations s, ulong eventId, ClubNoticeKind kind)
        => s.Cards.GetValueOrDefault($"{IntegrationSlot.ClubAnnouncements}:{Key(eventId, kind)}");
    public static bool Enabled(ClubOptions options, ClubNoticeKind kind) => kind == ClubNoticeKind.Announcement ? options.MeetingAnnouncements : options.MeetingReminderMinutes > 0;
    public static bool Due(ClubOptions options, DateTimeOffset start, DateTimeOffset now)
    {
        if (options.MeetingReminderMinutes <= 0 || start <= now)
            return false;
        var due = start.AddMinutes(-options.MeetingReminderMinutes);
        // Do not catch up an old reminder after long downtime or a changed configuration.
        return due <= now && now < due.AddMinutes(15);
    }
    public static bool Eligible(CommunityData d, ClubNoticeReservation p, DateTimeOffset now)
        => d.Access.Mode(Feature.BookClub) != AccessMode.Disabled && p.GuildId != 0 && p.ChannelId != 0 && p.EventId != 0 && p.Start > now &&
            d.CurrentClubBook?.Id == p.BookId && d.Meeting == new ClubMeeting(p.EventId, p.BookId, p.Start) &&
            d.Integrations.Get(IntegrationSlot.ClubAnnouncements) == p.ChannelId && Enabled(d.Integrations.Club, p.Kind) &&
            (p.Kind == ClubNoticeKind.Announcement || Due(d.Integrations.Club, p.Start, now)) &&
            Published(d.Integrations, p.EventId, p.Kind) is null && d.Integrations.Cards.Count < ConnectedContentRules.MaxCardRefs;
    public static bool Reserve(CommunityData d, ClubNoticeReservation p, DateTimeOffset now)
    {
        if (d.Integrations.PendingClubNotice is not null || !Eligible(d, p, now))
            return false;
        d.Integrations.PendingClubNotice = p;
        return true;
    }
    public static bool Complete(CommunityData d, ClubNoticeReservation p, ulong messageId)
    {
        // Recovery can link a successfully delivered message after disabling a feature or changing readings.
        if (d.Integrations.PendingClubNotice != p || messageId == 0 || d.Integrations.Get(IntegrationSlot.ClubAnnouncements) != p.ChannelId)
            return false;
        if (!ConnectedContentRules.CompareExchangeCard(d.Integrations, p.GuildId, null, new(IntegrationSlot.ClubAnnouncements, p.GuildId, p.ChannelId, messageId, p.Key)))
            return false;
        d.Integrations.PendingClubNotice = null;
        return true;
    }
    public static bool IsOwned(ClubNoticeReservation p, ulong botId, ulong authorId, IEnumerable<string?> footers)
        => botId != 0 && authorId == botId && footers.Any(x => x == p.Marker);
    public static Embed Render(ClubNoticeReservation p, Proposal book)
    {
        var e = new EmbedBuilder().WithAuthor(p.Kind == ClubNoticeKind.Announcement ? "📅 Spotkanie klubu książki" : "🔔 Przypomnienie o spotkaniu")
            .WithTitle(BookIdentity.Clip(book.Title, 256)).WithDescription(BookIdentity.Clip(book.Author, 120))
            .WithColor(new Color(0xD6A34A))
            .AddField("Kiedy", $"<t:{p.Start.ToUnixTimeSeconds()}:F> • <t:{p.Start.ToUnixTimeSeconds()}:R>")
            .AddField("Gdzie", $"[Wydarzenie Discorda](https://discord.com/events/{p.GuildId}/{p.EventId})")
            .WithFooter(p.Marker);
        if (CatalogJson.SafeCover(book.CoverUrl) is { } cover)
            e.WithThumbnailUrl(cover);
        return e.Build();
    }
}
public sealed class ClubNoticePublisher(CommunityStore store, ulong guildId)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static bool CanPublish(SocketGuild guild, SocketGuildUser? actor, SocketTextChannel channel)
    {
        var bot = guild.CurrentUser.GetPermissions(channel);
        if (!bot.ViewChannel || !bot.SendMessages || !bot.ReadMessageHistory || !bot.EmbedLinks)
            return false;
        if (actor is null)
            return true;
        var member = actor.GetPermissions(channel);
        return member.ViewChannel && member.ReadMessageHistory;
    }
    public async Task<string> PublishAsync(SocketGuild guild, SocketGuildUser? actor, ClubNoticeKind kind, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (guild.Id != guildId || kind == ClubNoticeKind.Announcement && (actor is null || actor.Guild.Id != guildId || !FeatureAccessService.CanManageClub(store, actor)))
                throw new ArgumentException("Brak dostępu do ogłoszeń.");
            var d = store.Read(x => x);
            var s = d.Integrations;
            if (d.CurrentClubBook is not { } book || d.Meeting is not { } meeting || meeting.BookId != book.Id)
                return "Najpierw utwórz wydarzenie dla aktualnej lektury.";
            if (!ClubNoticeRules.Enabled(s.Club, kind))
                return "Funkcja jest wyłączona.";
            if (ClubNoticeRules.Published(s, meeting.EventId, kind) is not null)
                return "Wiadomość została już opublikowana dla tego wydarzenia.";
            if (s.PendingClubNotice is not null)
                return "Poprzednia publikacja wymaga odzyskania przez administratora.";
            var channelId = s.Get(IntegrationSlot.ClubAnnouncements);
            var p = new ClubNoticeReservation(Guid.NewGuid().ToString("N"), guildId, channelId, book.Id, meeting.EventId, meeting.Start, kind);
            if (!ClubNoticeRules.Eligible(d, p, DateTimeOffset.UtcNow))
                return "Publikacja niedostępna (termin, konfiguracja lub limit kart).";
            if (guild.GetTextChannel(channelId) is not { } channel || channel.GetType() != typeof(SocketTextChannel) || !CanPublish(guild, actor, channel))
                return "Skonfiguruj kanał ogłoszeń oraz uprawnienia bota.";
            // Native changes are not silently synchronized. Refuse stale, deleted or cancelled events.
            IGuildScheduledEvent? evt;
            try
            {
                evt = await ((IGuild)guild).GetEventAsync(meeting.EventId);
            }
            catch (Discord.Net.HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound) { evt = null; }
            if (evt is null || evt.GuildId != guildId || evt.StartTime != meeting.Start || evt.Status != GuildScheduledEventStatus.Scheduled)
                return "Wydarzenie na Discordzie jest niedostępne lub zmieniło termin/status.";
            if (evt.ChannelId is ulong eventChannel && eventChannel != 0 &&
                (guild.GetChannel(eventChannel) is not { } vc || !guild.CurrentUser.GetPermissions(vc).ViewChannel || actor is not null && !actor.GetPermissions(vc).ViewChannel))
                return "Brak dostępu do kanału spotkania.";
            var reserved = await store.ChangeAsync(x => (actor is null || FeatureAccessService.CanManageClub(x.Access, ((IGuildUser)actor).RoleIds, FeatureAccessService.IsAdmin(actor), x.Integrations.Get(IntegrationSlot.ClubOrganizerRole))) && ClubNoticeRules.Reserve(x, p, DateTimeOffset.UtcNow), ct);
            if (!reserved)
                return "Stan klubu zmienił się. Publikacja nie została rozpoczęta.";
            var sent = await channel.SendMessageAsync(embed: ClubNoticeRules.Render(p, book), allowedMentions: AllowedMentions.None);
            var linked = await store.ChangeAuditedAsync(actor?.Id ?? 0, "Publikacja informacji klubowej", p.Key, x => ClubNoticeRules.Complete(x, p, sent.Id), ct: ct);
            return linked ? "Opublikowano wiadomość." : $"Wysłano wiadomość {sent.Id}; zapis wymaga odzyskania.";
        }
        finally { _gate.Release(); }
    }
    public async Task<string> RecoverAsync(SocketGuildUser actor, ulong messageId, bool clear)
    {
        await _gate.WaitAsync();
        try
        {
            if (actor.Guild.Id != guildId || !FeatureAccessService.IsAdmin(actor))
                throw new ArgumentException("Brak uprawnień.");
            var p = store.ReadIntegrations().PendingClubNotice;
            if (p is null)
                return "Nie ma oczekującej publikacji.";
            if (p.GuildId != guildId)
                throw new ArgumentException("Nieprawidłowy serwer rezerwacji.");
            if (clear)
            {
                var ok = await store.ChangeAuditedAsync(actor.Id, "Zwolnienie rezerwacji ogłoszenia", p.Key, d =>
                {
                    if (d.Integrations.PendingClubNotice != p)
                        return false;
                    d.Integrations.PendingClubNotice = null;
                    return true;
                });
                return ok ? "Zwolniono rezerwację. Nie usunięto żadnej wiadomości." : "Rezerwacja zmieniła się.";
            }
            if (actor.Guild.GetTextChannel(p.ChannelId) is not { } channel || !CanPublish(actor.Guild, actor, channel))
                return "Przywróć dostęp do kanału ogłoszeń.";
            IUserMessage? message;
            try
            {
                message = await ((IMessageChannel)channel).GetMessageAsync(messageId, CacheMode.AllowDownload) as IUserMessage;
            }
            catch (Discord.Net.HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound) { message = null; }
            if (message is null || !ClubNoticeRules.IsOwned(p, actor.Guild.CurrentUser.Id, message.Author.Id, message.Embeds.Select(x => x.Footer?.Text)))
                throw new ArgumentException("Wiadomość nie odpowiada rezerwacji bota.");
            var linked = await store.ChangeAuditedAsync(actor.Id, "Odzyskanie informacji klubowej", p.Key, d => ClubNoticeRules.Complete(d, p, messageId));
            return linked ? "Odzyskano publikację." : "Nie zapisano — przywróć poprzednie powiązanie kanału.";
        }
        finally { _gate.Release(); }
    }
}
