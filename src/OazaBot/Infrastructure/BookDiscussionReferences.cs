using Discord;
using Discord.WebSocket;
using System.Net;

namespace OazaBot.Infrastructure;

// New references are separate from legacy forum associations and card reservations.
// Only the author may create one; we retain identifiers, never message text.
public sealed record BookDiscussionReference(ulong GuildId, ulong ChannelId, ulong ParentId, ulong MessageId, ulong Owner, ConnectedBook Book)
{
    public string Key => $"{ChannelId}:{MessageId}";
    public string Url => $"https://discord.com/channels/{GuildId}/{ChannelId}" + (MessageId == 0 ? "" : "/" + MessageId);
}

public static class BookDiscussionRules
{
    public const int Limit = 2000;
    public const int OwnerLimit = 100;
    public static bool IsReferenceSlot(IntegrationSlot slot)
        => ConnectedContentRules.IsBookForum(slot) || slot is IntegrationSlot.ClubDiscussion or IntegrationSlot.BookJournal or IntegrationSlot.ReadingSessionChat or IntegrationSlot.NextRead;

    public static bool IsMapped(ServerIntegrations s, ulong parent)
        => parent != 0 && ServerIntegrationRules.Definitions.Any(d => IsReferenceSlot(d.Slot) && s.Get(d.Slot) == parent);

    public static (ulong Guild, ulong Channel, ulong Message) Parse(string raw)
    {
        var (guild, channel) = ConnectedContentRules.ParsePostUrl(raw);
        var parts = new Uri(raw.Trim()).AbsolutePath.Trim('/').Split('/');
        return (guild, channel, parts.Length == 4 ? ulong.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture) : 0);
    }

    public static bool Current(ServerIntegrations s, BookDiscussionReference reference, ulong guild)
        => guild != 0 && reference.GuildId == guild && reference.ChannelId != 0 && reference.Owner != 0 && IsMapped(s, reference.ParentId);

    public static void Link(ServerIntegrations s, BookDiscussionReference reference, ulong guild)
    {
        if (!s.Club.AuthorBookLinks || !Current(s, reference, guild))
            throw new ArgumentException("Powiązanie jest niedostępne.");
        var normalized = reference with
        {
            Book = ConnectedBook.Create(reference.Book.Title, reference.Book.Author, reference.Book.Isbn)
        };
        if (s.BookReferences.TryGetValue(reference.Key, out var existing))
        {
            if (existing == normalized)
                return;
            throw new ArgumentException("Najpierw odłącz poprzednie powiązanie.");
        }
        if (s.BookReferences.Count >= Limit || s.BookReferences.Values.Count(x => x.Owner == reference.Owner) >= OwnerLimit)
            throw new ArgumentException("Osiągnięto limit powiązań.");
        s.BookReferences.Add(reference.Key, normalized);
    }

    public static bool Unlink(ServerIntegrations s, ulong guild, ulong owner, ulong channel, ulong message)
    {
        var key = $"{channel}:{message}";
        return s.BookReferences.TryGetValue(key, out var reference) && reference.GuildId == guild &&
            reference.Owner == owner && s.BookReferences.Remove(key);
    }

    public static int Erase(ServerIntegrations s, ulong owner)
    {
        var keys = s.BookReferences.Where(x => x.Value.Owner == owner).Select(x => x.Key).ToArray();
        foreach (var key in keys)
            s.BookReferences.Remove(key);
        return keys.Length;
    }

    public static BookDiscussionReference[] Candidates(ServerIntegrations s, ulong guild, string query, ConnectedBook? exact = null)
    {
        if (!s.Club.LinkedDiscovery)
            return [];
        var q = BookIdentity.Normalize(query);
        var isbn = BookIdentity.Isbn(query);
        if (exact is null && (q.Length is < 2 or > 180))
            throw new ArgumentException("Wpisz od 2 do 180 znaków.");
        return s.BookReferences.Values.Where(x => Current(s, x, guild) &&
            (exact is not null ? x.Book.Matches(exact.Title, exact.Author, exact.Isbn, s.Club.MatchBookEditions) :
                isbn is not null && x.Book.Isbn == isbn ||
                BookIdentity.Normalize(x.Book.Title).Contains(q, StringComparison.Ordinal) ||
                BookIdentity.Normalize(x.Book.Author).Contains(q, StringComparison.Ordinal)))
            .OrderByDescending(x => x.MessageId == 0 ? x.ChannelId : x.MessageId).ToArray();
    }
}

internal sealed class BookDiscussionService(CommunityStore store)
{
    // Reject private, age-restricted, unknown and unsupported channel types rather than infer membership.
    private static SocketTextChannel? Readable(SocketGuildUser user, ulong id, out ulong parentId)
    {
        parentId = 0;
        if ((user.Guild.GetThreadChannel(id) as SocketGuildChannel ?? user.Guild.GetChannel(id)) is not SocketTextChannel channel || channel.IsNsfw)
            return null;
        if (channel is SocketThreadChannel thread)
        {
            if (thread.Type != ThreadType.PublicThread || thread.ParentChannel is not SocketGuildChannel parent || parent is not (SocketTextChannel or SocketForumChannel) ||
                parent is SocketTextChannel { IsNsfw: true } || parent is SocketForumChannel { IsNsfw: true } ||
                !CanRead(user, parent))
                return null;
            parentId = parent.Id;
        }
        else
        {
            if (channel.GetType() != typeof(SocketTextChannel))
                return null;
            parentId = channel.Id;
        }
        return CanRead(user, channel) ? channel : null;
    }

    private static bool CanRead(SocketGuildUser user, SocketGuildChannel channel)
    {
        var viewer = user.GetPermissions(channel);
        var bot = user.Guild.CurrentUser.GetPermissions(channel);
        return viewer.ViewChannel && viewer.ReadMessageHistory && bot.ViewChannel && bot.ReadMessageHistory;
    }

    public bool CanSee(SocketGuildUser user, ServerIntegrations s, BookDiscussionReference reference)
        => BookDiscussionRules.Current(s, reference, user.Guild.Id) &&
            Readable(user, reference.ChannelId, out var parent) is not null && parent == reference.ParentId;

    private static async Task<IMessage?> MessageAsync(SocketTextChannel channel, ulong id, CancellationToken ct)
    {
        try
        {
            return await ((IMessageChannel)channel).GetMessageAsync(id, CacheMode.AllowDownload, new RequestOptions { CancelToken = ct });
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) { return null; }
    }

    private void RequireLibrary(SocketGuildUser user)
        => FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)user);

    public void RequireMessageTarget(SocketGuildUser user, ulong channelId, ulong messageId)
    {
        RequireLibrary(user);
        var settings = store.ReadIntegrations();
        if (messageId == 0 || !settings.Club.AuthorBookLinks ||
            Readable(user, channelId, out var parent) is null || !BookDiscussionRules.IsMapped(settings, parent))
            throw new ArgumentException("Wybierz własną wiadomość w skonfigurowanym kanale.");
    }

    public async Task LinkAsync(SocketGuildUser user, string url, ConnectedBook book)
    {
        RequireLibrary(user);
        var (guild, channelId, messageId) = BookDiscussionRules.Parse(url);
        var settings = store.ReadIntegrations();
        if (guild != user.Guild.Id || !settings.Club.AuthorBookLinks ||
            Readable(user, channelId, out var parent) is not { } channel || !BookDiscussionRules.IsMapped(settings, parent))
            throw new ArgumentException("Wybierz własną wiadomość lub publiczny wątek w skonfigurowanym kanale.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        ulong owner = messageId == 0
            ? channel is SocketThreadChannel thread ? ((IThreadChannel)thread).OwnerId : 0UL
            : (await MessageAsync(channel, messageId, timeout.Token))?.Author.Id ?? 0UL;
        if (owner != user.Id || owner == 0)
            throw new ArgumentException("Możesz powiązać tylko własną wiadomość lub wątek.");
        // Existing forum-post associations retain their original publication/card lifecycle.
        if (messageId == 0 && channel is SocketThreadChannel { ParentChannel: SocketForumChannel })
            throw new ArgumentException("Dla całego postu na forum użyj Powiąż post z książką.");
        var reference = new BookDiscussionReference(guild, channelId, parent, messageId, owner, book);
        await store.ChangeAsync(d =>
        {
            FeatureAccessService.Require(d.Access, Feature.Library, (IGuildUser)user);
            if (!CanSee(user, d.Integrations, reference))
                throw new ArgumentException("Dostęp do kanału się zmienił.");
            BookDiscussionRules.Link(d.Integrations, reference, guild);
            return true;
        });
    }

    public Task<bool> UnlinkAsync(SocketGuildUser user, string url)
    {
        // Removal does not require the source message to still exist, or the feature to remain enabled.
        var (guild, channel, message) = BookDiscussionRules.Parse(url);
        if (guild != user.Guild.Id)
            throw new ArgumentException("Odnośnik należy do innego serwera.");
        return store.ChangeAsync(d => BookDiscussionRules.Unlink(d.Integrations, guild, user.Id, channel, message));
    }

    public async Task<BookDiscussionReference[]> FindAsync(SocketGuildUser user, string query, string creator, ConnectedBook? exact = null)
    {
        RequireLibrary(user);
        var settings = store.ReadIntegrations();
        var normalized = BookIdentity.Normalize(creator);
        bool MatchesCreator(BookDiscussionReference reference)
        {
            if (normalized.Length == 0)
                return true;
            var member = user.Guild.GetUser(reference.Owner);
            return reference.Owner.ToString() == normalized || member is not null &&
                (BookIdentity.Normalize(member.DisplayName).Contains(normalized, StringComparison.Ordinal) ||
                 BookIdentity.Normalize(member.Username).Contains(normalized, StringComparison.Ordinal));
        }
        // Limit REST lookups per user request and never return unverified/deleted message references.
        var candidates = BookDiscussionRules.Candidates(settings, user.Guild.Id, query, exact)
            .Where(x => CanSee(user, settings, x) && MatchesCreator(x)).Take(10).ToArray();
        var result = new List<BookDiscussionReference>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        foreach (var reference in candidates)
        {
            if (Readable(user, reference.ChannelId, out _) is not { } channel)
                continue;
            if (reference.MessageId == 0)
            {
                if (channel is SocketThreadChannel thread && ((IThreadChannel)thread).OwnerId == reference.Owner)
                    result.Add(reference);
            }
            else if ((await MessageAsync(channel, reference.MessageId, timeout.Token))?.Author.Id == reference.Owner)
                result.Add(reference);
            if (result.Count == 5)
                break;
        }
        RequireLibrary(user);
        var current = store.ReadIntegrations();
        return current.Club.LinkedDiscovery ? result.Where(x =>
            current.BookReferences.GetValueOrDefault(x.Key) == x && CanSee(user, current, x)).ToArray() : [];
    }
}
