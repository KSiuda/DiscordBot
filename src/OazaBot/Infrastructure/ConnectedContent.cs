using Discord.WebSocket;

namespace OazaBot.Infrastructure;

// A reference is guild-scoped, contains no message text and is never a grant of channel access.
public sealed record ConnectedBook(string Title, string Author, string? Isbn = null)
{
    public static ConnectedBook Create(string title, string author, string? isbn = null)
    {
        title = title.Trim();
        author = author.Trim();
        if (title.Length is < 1 or > 180 || author.Length is < 1 or > 120 || title.Any(char.IsControl) || author.Any(char.IsControl))
            throw new ArgumentException("Podaj poprawny tytuł i autora.");
        var normalized = BookIdentity.Isbn(isbn);
        if (!string.IsNullOrWhiteSpace(isbn) && normalized is null)
            throw new ArgumentException("Nieprawidłowy ISBN.");
        return new(title, author, normalized);
    }
    public bool Matches(string title, string author, string? isbn, bool matchEditions = false)
    {
        var other = BookIdentity.Isbn(isbn);
        if (Isbn is not null && other is not null)
        {
            if (Isbn == other)
                return true;
            if (!matchEditions)
                return false;
        }
        return BookIdentity.Normalize(Title) == BookIdentity.Normalize(title) && BookIdentity.Normalize(Author) == BookIdentity.Normalize(author);
    }
}
public sealed record BookPostLink(IntegrationSlot Slot, ulong GuildId, ulong ForumId, ulong ThreadId, ConnectedBook Book)
{
    public string Url => $"https://discord.com/channels/{GuildId}/{ThreadId}";
}
public sealed record ReadingDiscussion(Book Book, BookPostLink Link);
public sealed record PublishedCardRef(IntegrationSlot Slot, ulong GuildId, ulong ChannelId, ulong MessageId, string Key);
public static class ConnectedContentRules
{
    public const int MaxPostLinks = 1000;
    public const int MaxCardRefs = 500;
    public static bool IsBookForum(IntegrationSlot slot) => slot is IntegrationSlot.BuddyRead or IntegrationSlot.Reviews or IntegrationSlot.BookDiscussions or IntegrationSlot.Tbr;
    public static (ulong Guild, ulong Thread) ParsePostUrl(string raw)
    {
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var url) || url.Scheme != "https" ||
            !string.Equals(url.Host, "discord.com", StringComparison.OrdinalIgnoreCase) || !url.IsDefaultPort || url.UserInfo.Length != 0)
            throw new ArgumentException("Wklej odnośnik do postu na discord.com.");
        var p = url.AbsolutePath.Trim('/').Split('/');
        if (p.Length is not (3 or 4) || p[0] != "channels" || !ulong.TryParse(p[1], out var guild) || guild == 0 ||
            !ulong.TryParse(p[2], out var thread) || thread == 0 || (p.Length == 4 && (!ulong.TryParse(p[3], out var message) || message == 0)))
            throw new ArgumentException("Nieprawidłowy odnośnik do postu.");
        return (guild, thread);
    }
    public static bool IsCurrent(ServerIntegrations settings, BookPostLink link, ulong guildId)
        => guildId != 0 && link.GuildId == guildId && link.ForumId != 0 && link.ThreadId != 0 && IsBookForum(link.Slot) && settings.Get(link.Slot) == link.ForumId;
    public static void Link(ServerIntegrations settings, BookPostLink link, ulong guildId)
    {
        if (!IsCurrent(settings, link, guildId))
            throw new ArgumentException("Forum nie jest już powiązane z tą integracją.");
        if (settings.PendingPostCards.ContainsKey(link.ThreadId))
            throw new ArgumentException("Najpierw odzyskaj publikację karty postu.");
        var book = ConnectedBook.Create(link.Book.Title, link.Book.Author, link.Book.Isbn);
        var normalized = link with
        {
            Book = book
        };
        if (settings.BookPosts.TryGetValue(link.ThreadId, out var previous))
        {
            if (previous == normalized)
                return;
            throw new ArgumentException("Post jest już powiązany. Najpierw usuń poprzednie powiązanie.");
        }
        if (settings.BookPosts.Count >= MaxPostLinks)
            throw new ArgumentException("Osiągnięto limit powiązań.");
        settings.BookPosts.Add(link.ThreadId, normalized);
    }
    public static bool Unlink(ServerIntegrations settings, ulong guildId, ulong threadId)
    {
        if (!settings.BookPosts.TryGetValue(threadId, out var link) || link.GuildId != guildId)
            return false;
        if (settings.PendingPostCards.ContainsKey(threadId))
            throw new ArgumentException("Najpierw odzyskaj publikację karty postu.");
        return settings.BookPosts.Remove(threadId);
    }

    // Book forum permissions must be checked again when rendering these candidates for a member.
    public static BookPostLink[] Candidates(ServerIntegrations settings, ulong guildId, string title, string author, string? isbn = null)
        => settings.BookPosts.Values.Where(x => IsCurrent(settings, x, guildId) && x.Book.Matches(title, author, isbn, settings.Club.MatchBookEditions))
            .OrderBy(x => x.Slot).ThenBy(x => x.ThreadId).ToArray();

    // Build indexes once from the requesting member's shelf, not all guild libraries.
    // The visibility predicate is applied before any candidate reaches the caller.
    public static ReadingDiscussion[] Discover(ServerIntegrations settings, ulong guildId, ulong owner, IEnumerable<Book> books, string shelf, Func<BookPostLink, bool> visible)
    {
        if (shelf is not ("planowana" or "czytana" or "all"))
            throw new ArgumentException("Nieznana półka.");
        if (!settings.Club.ShelfDiscussionDiscovery || owner == 0 || guildId == 0)
            return [];
        var own = books.Where(b => b.Owner == owner && (shelf == "all" || b.Status == shelf))
            .OrderBy(b => b.Status == "czytana" ? 0 : b.Status == "planowana" ? 1 : 2).ThenBy(b => b.Title, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Id).ToArray();
        var byName = own.ToLookup(b => (BookIdentity.Normalize(b.Title), BookIdentity.Normalize(b.Author)));
        var byIsbn = own.Where(b => BookIdentity.Isbn(b.Isbn) is not null).ToLookup(b => BookIdentity.Isbn(b.Isbn)!);
        var order = own.Select((b, i) => (b.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var results = new List<ReadingDiscussion>();
        foreach (var link in settings.BookPosts.Values)
        {
            if (!IsCurrent(settings, link, guildId))
                continue;
            var candidates = byName[(BookIdentity.Normalize(link.Book.Title), BookIdentity.Normalize(link.Book.Author))];
            var isbn = BookIdentity.Isbn(link.Book.Isbn);
            var matches = isbn is null ? candidates : candidates.Concat(byIsbn[isbn]);
            var book = matches.Where(b => link.Book.Matches(b.Title, b.Author, b.Isbn, settings.Club.MatchBookEditions))
                .OrderBy(b => order[b.Id]).FirstOrDefault();
            if (book is not null && visible(link))
                results.Add(new(book, link));
        }
        return results.OrderBy(x => order[x.Book.Id]).ThenBy(x => x.Link.Slot).ThenBy(x => x.Link.ThreadId).ToArray();
    }
    // Search only explicit references; no message history or other readers' shelves are indexed.
    public static BookPostLink[] Search(ServerIntegrations settings, ulong guildId, string query, Func<BookPostLink, bool> visible)
    {
        if (!settings.Club.LinkedDiscovery || guildId == 0)
            return [];
        var normalized = BookIdentity.Normalize(query);
        if (normalized.Length is < 2 or > 180)
            throw new ArgumentException("Wpisz od 2 do 180 znaków.");
        var isbn = BookIdentity.Isbn(query);
        return settings.BookPosts.Values.Where(link => IsCurrent(settings, link, guildId) &&
            (isbn is not null && link.Book.Isbn == isbn ||
             BookIdentity.Normalize(link.Book.Title).Contains(normalized, StringComparison.Ordinal) ||
             BookIdentity.Normalize(link.Book.Author).Contains(normalized, StringComparison.Ordinal)))
            .Where(visible)
            .OrderByDescending(link => BookIdentity.Normalize(link.Book.Title) == normalized)
            .ThenByDescending(link => link.ThreadId)
            .ToArray();
    }
    public static bool CompareExchangeCard(ServerIntegrations settings, ulong guildId, PublishedCardRef? expected, PublishedCardRef replacement)
    {
        var d = ServerIntegrationRules.Definition(replacement.Slot);
        if (guildId == 0 || replacement.GuildId != guildId || replacement.ChannelId == 0 || replacement.MessageId == 0 ||
            replacement.Key.Length is < 1 or > 80 || replacement.Key.Any(char.IsControl) ||
            d.Kind != IntegrationKind.Text || !d.Publishes || settings.Get(replacement.Slot) != replacement.ChannelId)
            throw new ArgumentException("Nieprawidłowe powiązanie karty.");
        var key = $"{replacement.Slot}:{replacement.Key}";
        var current = settings.Cards.GetValueOrDefault(key);
        if (current != expected)
            return false;
        if (settings.Cards.Any(x => x.Key != key && x.Value.ChannelId == replacement.ChannelId && x.Value.MessageId == replacement.MessageId))
            throw new ArgumentException("Wiadomość jest już przypisana do innej karty.");
        if (current is null && settings.Cards.Count >= MaxCardRefs)
            throw new ArgumentException("Osiągnięto limit kart.");
        settings.Cards[key] = replacement;
        return true;
    }
}
// Explicit moderator or opt-in author linking only. No indexing message content. Archived/non-cached posts
// are unavailable until reopened; later readers must apply the same live visibility check.
public static class ConnectedContentService
{
    public static bool CanSee(SocketGuildUser user, BookPostLink link)
    {
        if (user.Guild.Id != link.GuildId)
            return false;
        var thread = user.Guild.GetThreadChannel(link.ThreadId);
        if (thread?.ParentChannel is not SocketForumChannel forum || forum.Id != link.ForumId)
            return false;
        var member = user.GetPermissions(forum);
        var bot = user.Guild.CurrentUser.GetPermissions(forum);
        var threadMember = user.GetPermissions(thread);
        var threadBot = user.Guild.CurrentUser.GetPermissions(thread);
        return member.ViewChannel && member.ReadMessageHistory && bot.ViewChannel && bot.ReadMessageHistory &&
            threadMember.ViewChannel && threadMember.ReadMessageHistory && threadBot.ViewChannel && threadBot.ReadMessageHistory;
    }
    public static BookPostLink[] FindVisible(CommunityStore store, SocketGuildUser viewer, Book book)
    {
        var s = store.ReadIntegrations();
        return s.Club.LinkedDiscovery ? ConnectedContentRules.Candidates(s, viewer.Guild.Id, book.Title, book.Author, book.Isbn).Where(x => CanSee(viewer, x)).ToArray() : [];
    }

    // The Discord thread owner is checked live; no author ID is copied into shared metadata.
    // Fingerprint binds an ephemeral action to the exact association the reader saw.
    public static string Fingerprint(BookPostLink link)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            System.Text.Json.JsonSerializer.Serialize(link))))[..24];
    public static BookPostLink RequireReadable(ServerIntegrations s, ulong guildId, ulong threadId, string? expected = null)
    {
        if (!s.Club.PostLibraryShortcut || !s.BookPosts.TryGetValue(threadId, out var link) || !ConnectedContentRules.IsCurrent(s, link, guildId) ||
            expected is not null && Fingerprint(link) != expected)
            throw new ArgumentException("Książka jest niedostępna lub powiązanie się zmieniło. Otwórz aktualny post.");
        return link;
    }
    public static BookPostLink ReadablePost(CommunityStore store, SocketGuildUser viewer, ulong threadId, string? expected = null)
    {
        if (!FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Library, (Discord.IGuildUser)viewer).Allowed)
            throw new ArgumentException("Brak dostępu do biblioteczki.");
        var link = RequireReadable(store.ReadIntegrations(), viewer.Guild.Id, threadId, expected);
        if (!CanSee(viewer, link))
            throw new ArgumentException("Brak dostępu do postu.");
        return link;
    }
    public static (int Id, bool Added) AddToTbr(CommunityData d, ulong owner, ConnectedBook book)
    {
        if (owner == 0)
            throw new ArgumentException("Nieprawidłowy użytkownik.");
        var safe = ConnectedBook.Create(book.Title, book.Author, book.Isbn);
        var entry = new Book(0, owner, safe.Title, safe.Author, 0, DateTimeOffset.UtcNow, "planowana", 0, Isbn: safe.Isbn);
        var existing = d.Books.FirstOrDefault(x => x.Owner == owner && BookIdentity.Same(x, entry));
        if (existing is not null)
            return (existing.Id, false);
        if (d.Books.Count(x => x.Owner == owner) >= 5000)
            throw new ArgumentException("Limit 5000 książek.");
        entry = entry with
        {
            Id = d.NextId++
        };
        d.Books.Add(entry);
        return (entry.Id, true);
    }
    public static bool CanLinkOwn(bool enabled, bool libraryAllowed, ulong actor, ulong threadOwner)
        => enabled && libraryAllowed && actor != 0 && actor == threadOwner;
    private static BookPostLink ResolveOwn(CommunityStore store, SocketGuildUser actor, string url, ConnectedBook book)
    {
        var (guild, threadId) = ConnectedContentRules.ParsePostUrl(url);
        var settings = store.ReadIntegrations();
        if (guild != actor.Guild.Id || actor.Guild.GetThreadChannel(threadId) is not { } thread || thread.ParentChannel is not SocketForumChannel forum)
            throw new ArgumentException("Otwórz istniejący post na tym serwerze i spróbuj ponownie.");
        if (!CanLinkOwn(settings.Club.AuthorBookLinks, FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Library, (Discord.IGuildUser)actor).Allowed, actor.Id, ((Discord.IThreadChannel)thread).OwnerId))
            throw new ArgumentException("Możesz powiązać tylko własny post, jeśli administrator włączył tę funkcję.");
        var slots = ServerIntegrationRules.Definitions.Where(x => ConnectedContentRules.IsBookForum(x.Slot) && settings.Get(x.Slot) == forum.Id).ToArray();
        if (slots.Length != 1)
            throw new ArgumentException("Forum musi być przypisane do jednej integracji książkowej.");
        var link = new BookPostLink(slots[0].Slot, guild, forum.Id, threadId, book);
        if (!CanSee(actor, link))
            throw new ArgumentException("Brak dostępu do postu.");
        return link;
    }
    public static BookPostLink? OwnPost(CommunityStore store, SocketGuildUser actor, ulong threadId)
    {
        var link = ResolveOwn(store, actor, $"https://discord.com/channels/{actor.Guild.Id}/{threadId}", ConnectedBook.Create("—", "—"));
        return store.Read(d =>
        {
            RequireOwn(d, actor, link);
            return d.Integrations.BookPosts.GetValueOrDefault(threadId);
        });
    }
    private static void RequireOwn(CommunityData d, SocketGuildUser actor, BookPostLink link)
    {
        if (!ConnectedContentRules.IsCurrent(d.Integrations, link, actor.Guild.Id) ||
            ServerIntegrationRules.Definitions.Count(x => ConnectedContentRules.IsBookForum(x.Slot) && d.Integrations.Get(x.Slot) == link.ForumId) != 1 ||
            actor.Guild.GetThreadChannel(link.ThreadId) is not { } thread ||
            !CanLinkOwn(d.Integrations.Club.AuthorBookLinks, FeatureAccessService.Evaluate(d.Access, Feature.Library, (Discord.IGuildUser)actor).Allowed, actor.Id, ((Discord.IThreadChannel)thread).OwnerId) ||
            !CanSee(actor, link))
            throw new ArgumentException("Powiązanie lub uprawnienia zmieniły się. Otwórz aktualny panel.");
    }
    public static Task<bool> LinkOwnAsync(CommunityStore store, SocketGuildUser actor, string url, ConnectedBook book)
    {
        var link = ResolveOwn(store, actor, url, book);
        return store.ChangeAsync(d =>
        {
            RequireOwn(d, actor, link);
            ConnectedContentRules.Link(d.Integrations, link, actor.Guild.Id);
            return true;
        });
    }
    public static Task<bool> UnlinkOwnAsync(CommunityStore store, SocketGuildUser actor, string url)
    {
        // Identity is irrelevant to removal; only the current forum mapping, thread and owner matter.
        var link = ResolveOwn(store, actor, url, ConnectedBook.Create("—", "—"));
        return store.ChangeAsync(d =>
        {
            RequireOwn(d, actor, link);
            return ConnectedContentRules.Unlink(d.Integrations, actor.Guild.Id, link.ThreadId);
        });
    }
    public static async Task LinkAsync(CommunityStore store, SocketGuildUser actor, string url, ConnectedBook book)
    {
        if (!actor.GuildPermissions.ManageGuild)
            throw new ArgumentException("Brak dostępu.");
        var (guild, threadId) = ConnectedContentRules.ParsePostUrl(url);
        if (guild != actor.Guild.Id || actor.Guild.GetThreadChannel(threadId)?.ParentChannel is not SocketForumChannel forum)
            throw new ArgumentException("Post niedostępny na tym serwerze. Otwórz istniejący post i spróbuj ponownie.");
        var settings = store.ReadIntegrations();
        var slots = ServerIntegrationRules.Definitions.Where(x => ConnectedContentRules.IsBookForum(x.Slot) && settings.Get(x.Slot) == forum.Id).ToArray();
        if (slots.Length != 1)
            throw new ArgumentException("Powiąż forum z dokładnie jedną integracją książkową.");
        var link = new BookPostLink(slots[0].Slot, guild, forum.Id, threadId, book);
        if (!CanSee(actor, link))
            throw new ArgumentException("Brak dostępu do postu.");
        await store.ChangeAuditedAsync(actor.Id, "powiązanie książki", threadId.ToString(), d => { ConnectedContentRules.Link(d.Integrations, link, guild); return true; });
    }
    public static async Task<bool> UnlinkAsync(CommunityStore store, SocketGuildUser actor, string url)
    {
        if (!actor.GuildPermissions.ManageGuild)
            throw new ArgumentException("Brak dostępu.");
        var (guild, threadId) = ConnectedContentRules.ParsePostUrl(url);
        if (guild != actor.Guild.Id)
            throw new ArgumentException("Post należy do innego serwera.");
        return await store.ChangeAuditedAsync(actor.Id, "usunięcie powiązania książki", threadId.ToString(), d => ConnectedContentRules.Unlink(d.Integrations, guild, threadId));
    }
}
