using Discord;
using Discord.WebSocket;
using System.Net;
using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub.Publication;

// A reservation is durable and has no initiating member ID. It blocks a second send
// until the first is linked or an administrator verifies the outcome.
public sealed record ClubEventReservation(string Token, ulong GuildId, int BookId, ulong ChannelId, DateTimeOffset Start, DateTimeOffset End)
{
    public string Marker => $"OazaBot • spotkanie klubowe • {Token}";
}
public static class ClubEventRules
{
    public static DateTimeOffset ResolveStart(CommunityData d, string input, TimeZoneInfo zone, DateTimeOffset now)
    {
        var poll = d.Integrations.Club.MeetingPoll ? ClubMeetingPollRules.Current(d) : null;
        if (poll?.Open == true)
            throw new ArgumentException("Najpierw zakończ albo anuluj ankietę terminów.");
        var selected = d.Integrations.Club.MeetingPoll ? ClubMeetingPollRules.SelectedDate(d) : null;
        DateTimeOffset start;
        if (string.IsNullOrWhiteSpace(input) && selected is { } chosen)
            start = chosen;
        else if (!CommunityRules.TryLocalDate(input, zone, out start))
            throw new ArgumentException("Podaj termin: RRRR-MM-DD GG:mm (czas polski).");
        if (start <= now || start > now.AddYears(1))
            throw new ArgumentException("Wybierz przyszły termin w ciągu roku.");
        if (selected is { } expected && start != expected)
            throw new ArgumentException("Data musi odpowiadać terminowi zatwierdzonemu w ankiecie.");
        return start;
    }
    public static bool Reserve(CommunityData d, ClubEventReservation pending)
    {
        if (pending.GuildId == 0 || pending.BookId <= 0 || d.CurrentClubBook?.Id != pending.BookId || d.Meeting?.BookId == pending.BookId ||
            d.Integrations.PendingClubEvent is not null || pending.End <= pending.Start)
            return false;
        if (pending.ChannelId != 0 && (!d.Integrations.Club.NativeVoiceEvent || d.Integrations.Get(IntegrationSlot.ClubVoice) != pending.ChannelId))
            return false;
        if (d.Integrations.Club.MeetingPoll && (ClubMeetingPollRules.Current(d)?.Open == true ||
            ClubMeetingPollRules.SelectedDate(d) is { } selected && selected != pending.Start))
            return false;
        d.Integrations.PendingClubEvent = pending;
        return true;
    }
    public static bool Complete(CommunityData d, ClubEventReservation pending, ulong eventId)
    {
        if (eventId == 0 || d.Integrations.PendingClubEvent != pending || d.CurrentClubBook?.Id != pending.BookId || d.Meeting?.BookId == pending.BookId)
            return false;
        d.Meeting = new(eventId, pending.BookId, pending.Start);
        d.Integrations.PendingClubEvent = null;
        return true;
    }
    public static bool Matches(ClubEventReservation p, ulong botId, ulong? creatorId, ulong guildId, ulong? channelId,
        GuildScheduledEventType type, DateTimeOffset start, string? description)
        => botId != 0 && creatorId == botId && guildId == p.GuildId && (channelId ?? 0) == p.ChannelId &&
            type == (p.ChannelId == 0 ? GuildScheduledEventType.External : GuildScheduledEventType.Voice) &&
            start == p.Start && description == p.Marker;
}
public sealed class ClubEventPublisher(CommunityStore store, ulong guildId)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    public async Task<string> PublishAsync(SocketGuildUser actor, bool voice, string name, string date, int minutes, string location, TimeZoneInfo zone)
    {
        await _gate.WaitAsync();
        try
        {
            if (actor.Guild.Id != guildId)
                throw new ArgumentException("Brak dostępu.");
            var d = store.Read(x => x);
            var guild = actor.Guild;
            bool Allowed(CommunityData x) => voice ? FeatureAccessService.CanManageClub(x.Access, ((IGuildUser)actor).RoleIds, FeatureAccessService.IsAdmin(actor), x.Integrations.Get(IntegrationSlot.ClubOrganizerRole)) && x.Integrations.Club.NativeVoiceEvent :
                FeatureAccessService.IsAdmin(actor) && x.Access.Mode(Feature.BookClub) != AccessMode.Disabled;
            if (!Allowed(d))
                throw new ArgumentException("Brak dostępu lub funkcja jest wyłączona.");
            if (d.CurrentClubBook is not { } book)
                throw new ArgumentException("Najpierw wybierz aktualną lekturę.");
            if (d.Integrations.PendingClubEvent is not null)
                throw new ArgumentException("Poprzednie tworzenie wydarzenia wymaga odzyskania przez administratora.");
            if (d.Meeting?.BookId == book.Id)
                throw new ArgumentException("Ta lektura ma już wydarzenie. Administrator może odłączyć poprzedni zapis po sprawdzeniu wydarzenia na Discordzie.");
            var start = ClubEventRules.ResolveStart(d, date, zone, DateTimeOffset.UtcNow);
            if (minutes is < 15 or > 1440)
                throw new ArgumentException("Czas trwania: 15–1440 minut.");
            name = string.IsNullOrWhiteSpace(name) ? BookIdentity.Clip("Klub książki — " + book.Title, 100) : name.Trim();
            if (name.Length > 100 || name.Any(char.IsControl))
                throw new ArgumentException("Nieprawidłowa nazwa wydarzenia.");
            ulong channelId = 0;
            if (voice)
            {
                channelId = d.Integrations.Get(IntegrationSlot.ClubVoice);
                if (channelId == 0 || guild.GetVoiceChannel(channelId) is not { } channel || channel.GetType() != typeof(SocketVoiceChannel))
                    throw new ArgumentException("Skonfiguruj istniejący kanał głosowy klubu.");
                var member = actor.GetPermissions(channel);
                var bot = guild.CurrentUser.GetPermissions(channel);
                if (!member.ViewChannel || !member.Connect || !bot.ViewChannel || !bot.Connect || !bot.CreateEvents)
                    throw new ArgumentException("Brak dostępu do kanału lub uprawnień bota do tworzenia wydarzeń.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(location) || location.Length > 100)
                    throw new ArgumentException("Podaj miejsce lub link.");
                if (!guild.CurrentUser.GuildPermissions.CreateEvents)
                    throw new ArgumentException("Bot nie może tworzyć wydarzeń.");
            }
            var p = new ClubEventReservation(Guid.NewGuid().ToString("N"), guildId, book.Id, channelId, start, start.AddMinutes(minutes));
            var reserved = await store.ChangeAsync(x => Allowed(x) && ClubEventRules.Reserve(x, p));
            if (!reserved)
                throw new ArgumentException("Konfiguracja spotkania zmieniła się. Otwórz aktualny panel.");
            // Once the reservation is stored, never automatically retry an ambiguous Discord API call.
            var evt = await guild.CreateEventAsync(name, p.Start, voice ? GuildScheduledEventType.Voice : GuildScheduledEventType.External,
                description: p.Marker, endTime: p.End, channelId: voice ? channelId : null, location: voice ? null : location);
            var linked = await store.ChangeAuditedAsync(actor.Id, "Spotkanie klubowe", evt.Id.ToString(), x => ClubEventRules.Complete(x, p, evt.Id));
            return $"Utworzono wydarzenie: https://discord.com/events/{guildId}/{evt.Id}" + (linked ? "" : " — zapis wymaga odzyskania.");
        }
        finally { _gate.Release(); }
    }
    public async Task<string> RecoverAsync(SocketGuildUser actor, ulong eventId, bool clear)
    {
        await _gate.WaitAsync();
        try
        {
            if (actor.Guild.Id != guildId || !FeatureAccessService.IsAdmin(actor))
                throw new ArgumentException("Brak uprawnień.");
            var p = store.ReadIntegrations().PendingClubEvent;
            if (p is null)
                return "Nie ma oczekującej rezerwacji wydarzenia.";
            if (p.GuildId != guildId)
                throw new ArgumentException("Nieprawidłowy serwer rezerwacji.");
            if (clear)
            {
                var ok = await store.ChangeAuditedAsync(actor.Id, "Zwolnienie rezerwacji wydarzenia", "klub", d =>
                {
                    if (d.Integrations.PendingClubEvent != p)
                        return false;
                    d.Integrations.PendingClubEvent = null;
                    return true;
                });
                return ok ? "Zwolniono rezerwację. Nie usunięto żadnego wydarzenia." : "Rezerwacja zmieniła się.";
            }
            IGuildScheduledEvent? evt;
            try
            {
                evt = await ((IGuild)actor.Guild).GetEventAsync(eventId);
            }
            catch (Discord.Net.HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound) { evt = null; }
            if (evt is null || !ClubEventRules.Matches(p, actor.Guild.CurrentUser.Id, evt.Creator?.Id, evt.GuildId, evt.ChannelId, evt.Type, evt.StartTime, evt.Description))
                throw new ArgumentException("Wydarzenie nie odpowiada rezerwacji bota.");
            var linked = await store.ChangeAuditedAsync(actor.Id, "Odzyskanie wydarzenia klubowego", eventId.ToString(), d => ClubEventRules.Complete(d, p, eventId));
            return linked ? "Odzyskano wydarzenie." : "Nie zapisano — stan klubu zmienił się.";
        }
        finally { _gate.Release(); }
    }
    public async Task<string> DetachAsync(SocketGuildUser actor)
    {
        await _gate.WaitAsync();
        try
        {
            if (actor.Guild.Id != guildId || !FeatureAccessService.IsAdmin(actor))
                throw new ArgumentException("Brak uprawnień.");
            var removed = await store.ChangeAuditedAsync(actor.Id, "Odłączenie wydarzenia klubowego", "klub", d =>
            {
                if (d.Integrations.PendingClubEvent is not null)
                    throw new ArgumentException("Najpierw odzyskaj lub zwolnij rezerwację.");
                if (d.Meeting is null)
                    return false;
                d.Meeting = null;
                return true;
            });
            return removed ? "Odłączono wydarzenie. Nie usunięto go z Discorda." : "Nie ma zapisanego wydarzenia.";
        }
        finally { _gate.Release(); }
    }
}
