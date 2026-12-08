using Discord;
using Discord.WebSocket;
using System.Net;
using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub.Publication;

public sealed record ClubCardContent(int BookId, string Title, string Author, string? CoverUrl, ulong EventId, DateTimeOffset? Meeting, bool AvailabilityOpen = false);
public static class ClubCardRules
{
    public const string Key = "current";
    public const string StorageKey = "ClubCurrentBook:" + Key;
    public static string Marker(ulong guildId) => $"OazaBot • książka miesiąca • {guildId}";
    public static ClubCardContent? Content(CommunityData d)
    {
        if (d.CurrentClubBook is not { } book)
            return null;
        var meeting = d.Meeting is { } m && m.BookId == book.Id ? m : null;
        return new(book.Id, book.Title, book.Author, CatalogJson.SafeCover(book.CoverUrl), meeting?.EventId ?? 0, meeting?.Start ?? (d.Integrations.Club.MeetingPoll ? ClubMeetingPollRules.SelectedDate(d) : null), meeting is null && d.Integrations.Club.MeetingPoll && ClubMeetingPollRules.Current(d)?.Open == true);
    }
    public static PublishedCardRef? Current(ServerIntegrations s) => s.Cards.GetValueOrDefault(StorageKey);
    public static bool Reserve(ServerIntegrations s, ulong guildId, ulong channelId, PublishedCardRef? expected)
    {
        if (guildId == 0 || channelId == 0 || s.Get(IntegrationSlot.ClubCurrentBook) != channelId ||
            s.PendingClubCardChannel != 0 || Current(s) != expected || expected is not null && expected.GuildId != guildId)
            return false;
        s.PendingClubCardChannel = channelId;
        return true;
    }
    public static bool Complete(ServerIntegrations s, ulong guildId, ulong channelId, ulong messageId, PublishedCardRef? expected)
    {
        if (channelId == 0 || s.PendingClubCardChannel != channelId || s.Get(IntegrationSlot.ClubCurrentBook) != channelId)
            return false;
        if (!ConnectedContentRules.CompareExchangeCard(s, guildId, expected, new(IntegrationSlot.ClubCurrentBook, guildId, channelId, messageId, Key)))
            return false;
        s.PendingClubCardChannel = 0;
        return true;
    }
    public static bool IsOwned(ulong botId, ulong authorId, IEnumerable<string?> footers, ulong guildId)
        => botId != 0 && authorId == botId && footers.Any(x => x == Marker(guildId));
    public static Embed Render(ulong guildId, ClubCardContent book)
    {
        var e = new EmbedBuilder().WithTitle(BookIdentity.Clip(book.Title, 256)).WithDescription(BookIdentity.Clip(book.Author, 120))
            .WithColor(new Color(0xD6A34A)).WithAuthor("📖 Książka miesiąca")
            .AddField("Spotkanie klubowe", book.Meeting is { } date ? $"<t:{date.ToUnixTimeSeconds()}:F>" + (book.EventId != 0 ? $"\n[Wydarzenie Discorda](https://discord.com/events/{guildId}/{book.EventId})" : "") : book.AvailabilityOpen ? "Trwa ankieta terminów — wybierz dostępność w /klub." : "Termin w trakcie ustalania")
            .AddField("Twój panel", "Użyj /klub, aby zobaczyć aktualną lekturę i głosowania.")
            .WithFooter(Marker(guildId));
        if (book.CoverUrl is { } cover)
            e.WithThumbnailUrl(cover);
        return e.Build();
    }
}

public sealed class ClubCardPublisher(CommunityStore store, ulong guildId)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (PublishedCardRef Ref, ClubCardContent Content)? _rendered;
    private static bool CanPublish(SocketGuild guild, SocketGuildUser? actor, SocketTextChannel channel)
    {
        var bot = guild.CurrentUser.GetPermissions(channel);
        if (!bot.ViewChannel || !bot.ReadMessageHistory || !bot.SendMessages || !bot.EmbedLinks)
            return false;
        if (actor is null)
            return true;
        var perms = actor.GetPermissions(channel);
        return perms.ViewChannel && perms.ReadMessageHistory;
    }
    private static bool Owned(SocketGuild guild, IUserMessage message) => ClubCardRules.IsOwned(guild.CurrentUser.Id, message.Author.Id, message.Embeds.Select(x => x.Footer?.Text), guild.Id);
    private static async Task<IUserMessage?> Fetch(SocketTextChannel channel, ulong id)
    {
        try
        {
            return await ((IMessageChannel)channel).GetMessageAsync(id, CacheMode.AllowDownload) as IUserMessage;
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound) { return null; }
    }
    public async Task<string> PublishAsync(SocketGuild guild, SocketGuildUser? actor = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var manual = actor is not null;
            if (guild.Id != guildId || manual && (actor!.Guild.Id != guildId || !FeatureAccessService.CanManageClub(store, actor)))
                throw new ArgumentException("Brak dostępu do publikacji.");
            var d = store.Read(x => x);
            if (d.Access.Mode(Feature.BookClub) == AccessMode.Disabled)
                return "Klub jest wyłączony.";
            var s = d.Integrations;
            if (!s.Club.CanPublish(!manual))
                return "Publikowanie lub automatyczne odświeżanie karty jest wyłączone.";
            var channelId = s.Get(IntegrationSlot.ClubCurrentBook);
            if (s.PendingClubCardChannel != 0)
                return "Poprzednia publikacja wymaga sprawdzenia. Użyj odzyskiwania karty.";
            if (channelId == 0 || guild.GetTextChannel(channelId) is not { } channel || channel.GetType() != typeof(SocketTextChannel) || !CanPublish(guild, actor, channel))
                return "Skonfiguruj dostępny kanał książki miesiąca i uprawnienia bota.";
            var book = ClubCardRules.Content(d);
            if (book is null)
                return "Najpierw ustaw aktualną lekturę.";
            var previous = ClubCardRules.Current(s);
            if (previous is not null && previous.GuildId != guildId)
                return "Nieprawidłowy zapis karty. Skontaktuj się z administracją.";
            if (previous is { } r && r.ChannelId == channelId)
            {
                if (!manual && _rendered is { } rendered && rendered.Ref == r && rendered.Content == book)
                    return "";
                var existing = await Fetch(channel, r.MessageId);
                if (existing is not null)
                {
                    if (!Owned(guild, existing))
                        return "Zapisana wiadomość nie jest kartą tego bota. Nie została zmieniona.";
                    if (!StillCurrent(r, book, actor))
                        return "Konfiguracja lub lektura zmieniła się. Spróbuj ponownie.";
                    await existing.ModifyAsync(m => { m.Content = ""; m.Embed = ClubCardRules.Render(guildId, book); m.AllowedMentions = AllowedMentions.None; });
                    _rendered = (r, book);
                    return "Zaktualizowano kartę książki miesiąca.";
                }
                if (!manual)
                    return ""; // never auto-create after deletion
            }
            else if (!manual)
                return "";
            // First creation is always an explicit operation, with a durable reservation.
            var reserved = await store.ChangeAsync(x => x.Access.Mode(Feature.BookClub) != AccessMode.Disabled && x.Integrations.Club.CanPublish(false) &&
                ClubCardRules.Content(x) == book && FeatureAccessService.CanManageClub(x.Access, ((IGuildUser)actor!).RoleIds, FeatureAccessService.IsAdmin(actor), x.Integrations.Get(IntegrationSlot.ClubOrganizerRole)) &&
                ClubCardRules.Reserve(x.Integrations, guildId, channelId, previous), ct);
            if (!reserved)
                return "Konfiguracja zmieniła się. Spróbuj ponownie.";
            var sent = await channel.SendMessageAsync(embed: ClubCardRules.Render(guildId, book), allowedMentions: AllowedMentions.None);
            var completed = await store.ChangeAuditedAsync(actor!.Id, "Publikacja książki miesiąca", channelId.ToString(),
                x => ClubCardRules.Complete(x.Integrations, guildId, channelId, sent.Id, previous), ct: ct);
            if (!completed)
                return $"Karta wysłana, ale zapis wymaga odzyskania. ID wiadomości: {sent.Id}.";
            _rendered = (new(IntegrationSlot.ClubCurrentBook, guildId, channelId, sent.Id, ClubCardRules.Key), book);
            return "Opublikowano kartę książki miesiąca.";
        }
        finally { _gate.Release(); }
    }
    private bool StillCurrent(PublishedCardRef r, ClubCardContent book, SocketGuildUser? actor)
        => store.Read(d => d.Access.Mode(Feature.BookClub) != AccessMode.Disabled && d.Integrations.Club.CanPublish(actor is null) && d.Integrations.PendingClubCardChannel == 0 &&
            d.Integrations.Get(IntegrationSlot.ClubCurrentBook) == r.ChannelId && ClubCardRules.Current(d.Integrations) == r && ClubCardRules.Content(d) == book &&
            (actor is null || FeatureAccessService.CanManageClub(d.Access, ((IGuildUser)actor).RoleIds, FeatureAccessService.IsAdmin(actor), d.Integrations.Get(IntegrationSlot.ClubOrganizerRole))));
    public async Task<string> RecoverAsync(SocketGuildUser actor, ulong messageId, bool clear, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (actor.Guild.Id != guildId || !FeatureAccessService.IsAdmin(actor))
                throw new ArgumentException("Wymagane zarządzanie serwerem.");
            var s = store.ReadIntegrations();
            var channelId = s.PendingClubCardChannel;
            if (channelId == 0)
                return "Nie ma publikacji oczekującej na odzyskanie.";
            if (clear)
            {
                var cleared = await store.ChangeAuditedAsync(actor.Id, "Anulowanie rezerwacji karty", channelId.ToString(), d =>
                {
                    if (d.Integrations.PendingClubCardChannel != channelId)
                        return false;
                    d.Integrations.PendingClubCardChannel = 0;
                    return true;
                }, ct: ct);
                return cleared ? "Zwolniono rezerwację. Nie usunięto żadnej wiadomości." : "Rezerwacja zmieniła się.";
            }
            if (s.Get(IntegrationSlot.ClubCurrentBook) != channelId || actor.Guild.GetTextChannel(channelId) is not { } channel || !CanPublish(actor.Guild, actor, channel))
                return "Przywróć powiązanie z kanałem oczekującej karty i jego uprawnienia.";
            var message = await Fetch(channel, messageId);
            if (message is null || !Owned(actor.Guild, message))
                return "Nie znaleziono pasującej wiadomości bota.";
            var expected = ClubCardRules.Current(s);
            var ok = await store.ChangeAuditedAsync(actor.Id, "Odzyskanie karty książki miesiąca", channelId.ToString(), d => ClubCardRules.Complete(d.Integrations, guildId, channelId, messageId, expected), ct: ct);
            _rendered = null;
            return ok ? "Odzyskano kartę." : "Rezerwacja lub konfiguracja zmieniła się.";
        }
        finally { _gate.Release(); }
    }
}
