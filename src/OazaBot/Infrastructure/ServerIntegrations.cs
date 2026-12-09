using Discord;
using Discord.WebSocket;
using OazaBot.Features.BookClub.Publication;
using OazaBot.Features.ReadingEvents;

namespace OazaBot.Infrastructure;

// Stable persisted keys. Unconfigured slots never resolve to a default channel.
public enum IntegrationSlot
{
    ClubAnnouncements, ClubCurrentBook, ClubArchive, ClubDiscussion, ClubVoice,
    ClubMemberRole, ClubOrganizerRole, BuddyRead, Reviews, BookDiscussions,
    Challenges, Tbr, LiteraryContests, BookJournal, DailyQuestion, NextRead, ReadingSessionAnnouncements, ReadingSessionChat
}
public enum IntegrationKind
{
    Text, Forum, Voice, Role
}
public sealed record IntegrationDefinition(IntegrationSlot Slot, string Label, IntegrationKind Kind, bool Publishes = false);
public sealed class ServerIntegrations
{
    public Dictionary<IntegrationSlot, ulong> Targets { get; set; } = new();
    public Dictionary<ulong, BookPostLink> BookPosts { get; set; } = new();
    public Dictionary<string, BookDiscussionReference> BookReferences { get; set; } = new();
    public Dictionary<string, PublishedCardRef> Cards { get; set; } = new();
    public Dictionary<ulong, PostCardReference> PostCards { get; set; } = new();
    public Dictionary<ulong, PostCardReservation> PendingPostCards { get; set; } = new();
    public List<ReadingSession> ReadingSessions { get; set; } = new();
    public ClubOptions Club { get; set; } = new();
    public ArchiveCardReservation? PendingArchiveCard
    {
        get; set;
    }
    public ClubNoticeReservation? PendingClubNotice
    {
        get; set;
    }
    public ClubEventReservation? PendingClubEvent
    {
        get; set;
    }
    public ulong PendingClubCardChannel
    {
        get; set;
    }
    public ServerIntegrations Snapshot() => new() { Targets = new(Targets), BookPosts = new(BookPosts), BookReferences = new(BookReferences), Cards = new(Cards), PostCards = new(PostCards), PendingPostCards = new(PendingPostCards), ReadingSessions = new(ReadingSessions), Club = Club, PendingArchiveCard = PendingArchiveCard, PendingClubNotice = PendingClubNotice, PendingClubEvent = PendingClubEvent, PendingClubCardChannel = PendingClubCardChannel };
    public ulong Get(IntegrationSlot slot) => Targets.GetValueOrDefault(slot);
    public void Set(IntegrationSlot slot, ulong id)
    {
        ServerIntegrationRules.Definition(slot);
        if (id == 0)
            Targets.Remove(slot);
        else
            Targets[slot] = id;
    }
}
public static class ServerIntegrationRules
{
    public static IReadOnlyList<IntegrationDefinition> Definitions
    {
        get;
    } = Array.AsReadOnly(new IntegrationDefinition[]{
        new(IntegrationSlot.ClubAnnouncements,"Klub — ogłoszenia",IntegrationKind.Text,true),
        new(IntegrationSlot.ClubCurrentBook,"Klub — książka miesiąca",IntegrationKind.Text,true),
        new(IntegrationSlot.ClubArchive,"Klub — archiwum",IntegrationKind.Text,true),
        new(IntegrationSlot.ClubDiscussion,"Klub — dyskusje",IntegrationKind.Text),
        new(IntegrationSlot.ClubVoice,"Klub — spotkania głosowe",IntegrationKind.Voice),
        new(IntegrationSlot.ClubMemberRole,"Klub — rola uczestnika",IntegrationKind.Role),
        new(IntegrationSlot.ClubOrganizerRole,"Klub — rola organizatora",IntegrationKind.Role),
        new(IntegrationSlot.BuddyRead,"Buddy Read — forum",IntegrationKind.Forum,true),
        new(IntegrationSlot.Reviews,"Recenzje — forum",IntegrationKind.Forum),
        new(IntegrationSlot.BookDiscussions,"Dyskusje o książkach — forum",IntegrationKind.Forum),
        new(IntegrationSlot.Challenges,"Wyzwania — forum",IntegrationKind.Forum,true),
        new(IntegrationSlot.Tbr,"TBR — forum",IntegrationKind.Forum),
        new(IntegrationSlot.LiteraryContests,"Konkursy literackie",IntegrationKind.Text,true),
        new(IntegrationSlot.BookJournal,"Dziennik czytelniczy",IntegrationKind.Text),
        new(IntegrationSlot.DailyQuestion,"Pytanie dnia",IntegrationKind.Text,true),
        new(IntegrationSlot.NextRead,"Pick My Next Read",IntegrationKind.Text),
        new(IntegrationSlot.ReadingSessionAnnouncements,"Czytanki — ogłoszenia",IntegrationKind.Text),
        new(IntegrationSlot.ReadingSessionChat,"Czytanki — rozmowy",IntegrationKind.Text)
    });
    public static IntegrationDefinition Definition(IntegrationSlot slot) => Definitions.SingleOrDefault(x => x.Slot == slot)
        ?? throw new ArgumentException("Nieznany rodzaj integracji.");
    public static bool TrySlot(string? raw, out IntegrationSlot slot)
        => Enum.TryParse(raw, false, out slot) && Enum.IsDefined(slot) && slot.ToString() == raw;
    public static bool IsTargetAllowed(IntegrationDefinition definition, IntegrationKind actual, ulong guildId, ulong targetGuildId, ulong id)
        => id != 0 && guildId != 0 && guildId == targetGuildId && definition.Kind == actual && (actual != IntegrationKind.Role || id != guildId);
}
public sealed record IntegrationTarget(ulong Id, string Name);
public sealed record IntegrationStatus(bool Exists, bool Ready, string Description);
public static class ServerIntegrationService
{
    private static IntegrationKind? Kind(SocketGuildChannel channel) => channel switch
    {
        SocketForumChannel => IntegrationKind.Forum,
        SocketVoiceChannel => IntegrationKind.Voice,
        SocketTextChannel t when t.GetType() == typeof(SocketTextChannel) => IntegrationKind.Text,
        _ => null
    };
    public static IntegrationTarget[] Options(SocketGuild guild, IntegrationSlot slot, SocketGuildUser? viewer = null)
    {
        var definition = ServerIntegrationRules.Definition(slot);
        if (definition.Kind == IntegrationKind.Role)
            return guild.Roles.Where(r => r.Id != guild.Id).OrderBy(r => r.Name).ThenBy(r => r.Id).Select(r => new IntegrationTarget(r.Id, r.Name)).ToArray();
        return guild.Channels.Where(c => Kind(c) == definition.Kind && (viewer is null || viewer.GetPermissions(c).ViewChannel))
            .OrderBy(c => c.Name).ThenBy(c => c.Id).Select(c => new IntegrationTarget(c.Id, c.Name)).ToArray();
    }
    public static IntegrationStatus Inspect(SocketGuild guild, IntegrationSlot slot, ulong id)
    {
        var definition = ServerIntegrationRules.Definition(slot);
        if (id == 0)
            return new(false, false, "Nie skonfigurowano");
        if (definition.Kind == IntegrationKind.Role)
        {
            var role = guild.GetRole(id);
            if (role is null || id == guild.Id)
                return new(false, false, "Rola nie istnieje lub jest niedozwolona");
            return new(true, true, "Rola istnieje");
        }
        var channel = guild.GetChannel(id);
        if (channel is null || Kind(channel) is not { } actual || !ServerIntegrationRules.IsTargetAllowed(definition, actual, guild.Id, channel.Guild.Id, id))
            return new(false, false, "Kanał nie istnieje lub ma niewłaściwy typ");
        var p = guild.CurrentUser.GetPermissions(channel);
        if (!p.ViewChannel)
            return new(true, false, "Bot nie widzi kanału");
        if (definition.Kind != IntegrationKind.Voice && !p.ReadMessageHistory)
            return new(true, false, "Brak uprawnienia do historii wiadomości");
        if (definition.Publishes && definition.Kind == IntegrationKind.Text && !p.SendMessages)
            return new(true, false, "Brak uprawnienia do wysyłania wiadomości");
        if (definition.Publishes && definition.Kind == IntegrationKind.Forum && !p.SendMessagesInThreads)
            return new(true, false, "Brak uprawnienia do wysyłania w wątkach");
        if (definition.Publishes && !p.EmbedLinks)
            return new(true, false, "Brak uprawnienia do osadzania kart");
        return new(true, true, "Podstawowe uprawnienia OK");
    }
    public static async Task<IntegrationStatus> SetAsync(CommunityStore store, SocketGuild guild, IntegrationSlot slot, ulong id, ulong actor, SocketGuildUser? viewer = null)
    {
        ServerIntegrationRules.Definition(slot);
        if (viewer is not null && (viewer.Guild.Id != guild.Id || !viewer.GuildPermissions.ManageGuild))
            throw new ArgumentException("Brak uprawnień administracyjnych.");
        if (id != 0 && (!Options(guild, slot, viewer).Any(x => x.Id == id)))
            throw new ArgumentException("Wybierz istniejący kanał lub rolę właściwego typu na tym serwerze.");
        var status = Inspect(guild, slot, id);
        if (id != 0 && !status.Exists)
            throw new ArgumentException(status.Description);
        await store.ChangeAuditedAsync(actor, "integracja", slot.ToString(), d => { d.Integrations.Set(slot, id); return true; });
        return status;
    }
}
