using Discord;
using Discord.WebSocket;
using System.Net;
using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub.Publication;

public sealed record ArchiveCardReservation(ulong GuildId, ulong ChannelId, string EntryId, int Revision, string Token)
{
    public string Key => $"reading-{EntryId}";
    public string Prefix => $"OazaBot • archiwum • {GuildId} • {EntryId} • ";
    public string Marker => Prefix + Token;
}
public static class ArchiveCardRules
{
    public static string Key(string id) => $"reading-{id}";
    public static PublishedCardRef? Published(ServerIntegrations s, string id) => s.Cards.GetValueOrDefault($"{IntegrationSlot.ClubArchive}:{Key(id)}");
    public static bool Enabled(CommunityData d) => d.Access.Mode(Feature.BookClub) != AccessMode.Disabled && d.Integrations.Club.ReadingArchive && d.Integrations.Club.PublishArchive;
    public static bool Eligible(CommunityData d, ArchiveCardReservation p)
        => Enabled(d) && p.GuildId != 0 && p.ChannelId != 0 && d.Integrations.Get(IntegrationSlot.ClubArchive) == p.ChannelId &&
            d.ReadingArchive.Any(x => x.Id == p.EntryId && x.Revision == p.Revision);
    public static bool Reserve(CommunityData d, ArchiveCardReservation p)
    {
        if (!Eligible(d, p) || d.Integrations.PendingArchiveCard is not null || Published(d.Integrations, p.EntryId) is not null || d.Integrations.Cards.Count >= ConnectedContentRules.MaxCardRefs)
            return false;
        d.Integrations.PendingArchiveCard = p;
        return true;
    }
    public static bool Complete(CommunityData d, ArchiveCardReservation p, ulong messageId)
    {
        if (d.Integrations.PendingArchiveCard != p || messageId == 0 || d.Integrations.Get(IntegrationSlot.ClubArchive) != p.ChannelId)
            return false;
        if (!ConnectedContentRules.CompareExchangeCard(d.Integrations, p.GuildId, null, new(IntegrationSlot.ClubArchive, p.GuildId, p.ChannelId, messageId, p.Key)))
            return false;
        d.Integrations.PendingArchiveCard = null;
        return true;
    }
    public static bool IsOwned(ArchiveCardReservation p, ulong bot, ulong author, IEnumerable<string?> footers, bool exact)
        => bot != 0 && bot == author && footers.Any(x => exact ? x == p.Marker : x is not null && x.StartsWith(p.Prefix, StringComparison.Ordinal));
}
public sealed class ClubArchivePublisher(CommunityStore store, ulong guildId)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static bool CanPublish(SocketGuildUser actor, SocketTextChannel channel)
    {
        var bot = actor.Guild.CurrentUser.GetPermissions(channel);
        var member = actor.GetPermissions(channel);
        return bot.ViewChannel && bot.SendMessages && bot.ReadMessageHistory && bot.EmbedLinks && member.ViewChannel && member.ReadMessageHistory;
    }
    private static bool Manager(CommunityData d, SocketGuildUser actor)
        => FeatureAccessService.CanManageClub(d.Access, ((IGuildUser)actor).RoleIds, FeatureAccessService.IsAdmin(actor), d.Integrations.Get(IntegrationSlot.ClubOrganizerRole));
    private static async Task<IUserMessage?> Fetch(SocketTextChannel channel, ulong id)
    {
        try
        {
            return await ((IMessageChannel)channel).GetMessageAsync(id, CacheMode.AllowDownload) as IUserMessage;
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound) { return null; }
    }
    public async Task<string> PublishAsync(SocketGuildUser actor, string id, int revision)
    {
        await _gate.WaitAsync();
        try
        {
            var d = store.Read(x => x);
            if (actor.Guild.Id != guildId || !Manager(d, actor))
                throw new ArgumentException("Brak uprawnień.");
            var book = ClubArchiveRules.Get(d, id, revision);
            var s = d.Integrations;
            if (!ArchiveCardRules.Enabled(d))
                return "Publikowanie archiwum jest wyłączone.";
            if (s.PendingArchiveCard is not null)
                return "Poprzednia publikacja wymaga odzyskania przez administratora.";
            var channelId = s.Get(IntegrationSlot.ClubArchive);
            if (channelId == 0 || actor.Guild.GetTextChannel(channelId) is not { } channel || channel.GetType() != typeof(SocketTextChannel) || !CanPublish(actor, channel))
                return "Skonfiguruj kanał archiwum i uprawnienia bota.";
            var p = new ArchiveCardReservation(guildId, channelId, id, revision, Guid.NewGuid().ToString("N"));
            if (ArchiveCardRules.Published(s, id) is { } previous)
            {
                if (previous.GuildId != guildId || previous.ChannelId != channelId)
                    return "Karta znajduje się w poprzednim kanale. Przywróć powiązanie kanału, aby ją odświeżyć.";
                var message = await Fetch(channel, previous.MessageId);
                if (message is null || !ArchiveCardRules.IsOwned(p, actor.Guild.CurrentUser.Id, message.Author.Id, message.Embeds.Select(x => x.Footer?.Text), false))
                    return "Nie znaleziono własnej karty bota. Nie utworzono duplikatu.";
                if (!store.Read(x => Manager(x, actor) && ArchiveCardRules.Eligible(x, p) && x.Integrations.PendingArchiveCard is null && ArchiveCardRules.Published(x.Integrations, id) == previous))
                    return "Stan archiwum zmienił się. Otwórz aktualny panel.";
                var marker = message.Embeds.Select(x => x.Footer?.Text).First(x => x is not null && x.StartsWith(p.Prefix, StringComparison.Ordinal));
                await message.ModifyAsync(m => { m.Content = ""; m.Embed = ClubArchiveRules.Render(book, guildId, 1, 1, marker); m.AllowedMentions = AllowedMentions.None; });
                return "Odświeżono istniejącą kartę archiwalną.";
            }
            if (!await store.ChangeAsync(x => Manager(x, actor) && ArchiveCardRules.Reserve(x, p)))
                return "Publikacja niedostępna (konfiguracja, stan wpisu lub limit kart).";
            var sent = await channel.SendMessageAsync(embed: ClubArchiveRules.Render(book, guildId, 1, 1, p.Marker), allowedMentions: AllowedMentions.None);
            var ok = await store.ChangeAuditedAsync(actor.Id, "Publikacja archiwum", id, x => ArchiveCardRules.Complete(x, p, sent.Id));
            return ok ? "Opublikowano kartę archiwalną." : $"Wysłano wiadomość {sent.Id}; zapis wymaga odzyskania.";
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
            var p = store.ReadIntegrations().PendingArchiveCard;
            if (p is null)
                return "Nie ma oczekującej publikacji.";
            if (p.GuildId != guildId)
                throw new ArgumentException("Nieprawidłowy serwer rezerwacji.");
            if (clear)
            {
                var ok = await store.ChangeAuditedAsync(actor.Id, "Zwolnienie rezerwacji archiwum", p.EntryId, d =>
                {
                    if (d.Integrations.PendingArchiveCard != p)
                        return false;
                    d.Integrations.PendingArchiveCard = null;
                    return true;
                });
                return ok ? "Zwolniono rezerwację. Nie usunięto żadnej wiadomości." : "Rezerwacja zmieniła się.";
            }
            if (actor.Guild.GetTextChannel(p.ChannelId) is not { } channel || !CanPublish(actor, channel))
                return "Przywróć dostęp do kanału archiwum.";
            var message = await Fetch(channel, messageId);
            if (message is null || !ArchiveCardRules.IsOwned(p, actor.Guild.CurrentUser.Id, message.Author.Id, message.Embeds.Select(x => x.Footer?.Text), true))
                throw new ArgumentException("Wiadomość nie odpowiada rezerwacji bota.");
            var linked = await store.ChangeAuditedAsync(actor.Id, "Odzyskanie karty archiwum", p.EntryId, d => ArchiveCardRules.Complete(d, p, messageId));
            return linked ? "Odzyskano publikację." : "Nie zapisano — przywróć poprzednie powiązanie kanału.";
        }
        finally { _gate.Release(); }
    }
}
