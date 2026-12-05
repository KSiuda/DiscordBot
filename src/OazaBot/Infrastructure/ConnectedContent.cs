using Discord.WebSocket;

namespace OazaBot.Infrastructure;

// A reference is guild-scoped, contains no message text and is never a grant of channel access.
public sealed record ConnectedBook(string Title,string Author,string? Isbn=null)
{
    public static ConnectedBook Create(string title,string author,string? isbn=null)
    {
        title=title.Trim();author=author.Trim();
        if(title.Length is <1 or >180||author.Length is <1 or >120||title.Any(char.IsControl)||author.Any(char.IsControl))
            throw new ArgumentException("Podaj poprawny tytuł i autora.");
        var normalized=BookIdentity.Isbn(isbn);
        if(!string.IsNullOrWhiteSpace(isbn)&&normalized is null)throw new ArgumentException("Nieprawidłowy ISBN.");
        return new(title,author,normalized);
    }
    public bool Matches(string title,string author,string? isbn)
    {
        var other=BookIdentity.Isbn(isbn);
        if(Isbn is not null&&other is not null)return Isbn==other;
        return BookIdentity.Normalize(Title)==BookIdentity.Normalize(title)&&BookIdentity.Normalize(Author)==BookIdentity.Normalize(author);
    }
}
public sealed record BookPostLink(IntegrationSlot Slot,ulong GuildId,ulong ForumId,ulong ThreadId,ConnectedBook Book)
{
    public string Url=>$"https://discord.com/channels/{GuildId}/{ThreadId}";
}
public sealed record PublishedCardRef(IntegrationSlot Slot,ulong GuildId,ulong ChannelId,ulong MessageId,string Key);
public static class ConnectedContentRules
{
    public const int MaxPostLinks=1000;
    public const int MaxCardRefs=500;
    public static bool IsBookForum(IntegrationSlot slot)=>slot is IntegrationSlot.BuddyRead or IntegrationSlot.Reviews or IntegrationSlot.BookDiscussions or IntegrationSlot.Tbr;
    public static (ulong Guild,ulong Thread) ParsePostUrl(string raw)
    {
        if(!Uri.TryCreate(raw.Trim(),UriKind.Absolute,out var url)||url.Scheme!="https"||
            !string.Equals(url.Host,"discord.com",StringComparison.OrdinalIgnoreCase)||!url.IsDefaultPort||url.UserInfo.Length!=0)
            throw new ArgumentException("Wklej odnośnik do postu na discord.com.");
        var p=url.AbsolutePath.Trim('/').Split('/');
        if(p.Length is not (3 or 4)||p[0]!="channels"||!ulong.TryParse(p[1],out var guild)||guild==0||
            !ulong.TryParse(p[2],out var thread)||thread==0||(p.Length==4&&(!ulong.TryParse(p[3],out var message)||message==0)))
            throw new ArgumentException("Nieprawidłowy odnośnik do postu.");
        return(guild,thread);
    }
    public static bool IsCurrent(ServerIntegrations settings,BookPostLink link,ulong guildId)
        =>guildId!=0&&link.GuildId==guildId&&link.ForumId!=0&&link.ThreadId!=0&&IsBookForum(link.Slot)&&settings.Get(link.Slot)==link.ForumId;
    public static void Link(ServerIntegrations settings,BookPostLink link,ulong guildId)
    {
        if(!IsCurrent(settings,link,guildId))throw new ArgumentException("Forum nie jest już powiązane z tą integracją.");
        var book=ConnectedBook.Create(link.Book.Title,link.Book.Author,link.Book.Isbn);
        var normalized=link with{Book=book};
        if(settings.BookPosts.TryGetValue(link.ThreadId,out var previous)){
            if(previous==normalized)return;
            throw new ArgumentException("Post jest już powiązany. Najpierw usuń poprzednie powiązanie.");
        }
        if(settings.BookPosts.Count>=MaxPostLinks)throw new ArgumentException("Osiągnięto limit powiązań.");
        settings.BookPosts.Add(link.ThreadId,normalized);
    }
    public static bool Unlink(ServerIntegrations settings,ulong guildId,ulong threadId)
        =>settings.BookPosts.TryGetValue(threadId,out var link)&&link.GuildId==guildId&&settings.BookPosts.Remove(threadId);

    // Book forum permissions must be checked again when rendering these candidates for a member.
    public static BookPostLink[] Candidates(ServerIntegrations settings,ulong guildId,string title,string author,string? isbn=null)
        =>settings.BookPosts.Values.Where(x=>IsCurrent(settings,x,guildId)&&x.Book.Matches(title,author,isbn))
            .OrderBy(x=>x.Slot).ThenBy(x=>x.ThreadId).ToArray();

    public static bool CompareExchangeCard(ServerIntegrations settings,ulong guildId,PublishedCardRef? expected,PublishedCardRef replacement)
    {
        var d=ServerIntegrationRules.Definition(replacement.Slot);
        if(guildId==0||replacement.GuildId!=guildId||replacement.ChannelId==0||replacement.MessageId==0||
            replacement.Key.Length is <1 or >80||replacement.Key.Any(char.IsControl)||
            d.Kind!=IntegrationKind.Text||!d.Publishes||settings.Get(replacement.Slot)!=replacement.ChannelId)
            throw new ArgumentException("Nieprawidłowe powiązanie karty.");
        var key=$"{replacement.Slot}:{replacement.Key}";
        var current=settings.Cards.GetValueOrDefault(key);
        if(current!=expected)return false;
        if(settings.Cards.Any(x=>x.Key!=key&&x.Value.ChannelId==replacement.ChannelId&&x.Value.MessageId==replacement.MessageId))
            throw new ArgumentException("Wiadomość jest już przypisana do innej karty.");
        if(current is null&&settings.Cards.Count>=MaxCardRefs)throw new ArgumentException("Osiągnięto limit kart.");
        settings.Cards[key]=replacement;
        return true;
    }
}
// Explicit moderator linking only. No indexing message content. Archived/non-cached posts
// are unavailable until reopened; later readers must apply the same live visibility check.
public static class ConnectedContentService
{
    public static bool CanSee(SocketGuildUser user,BookPostLink link)
    {
        if(user.Guild.Id!=link.GuildId)return false;
        var thread=user.Guild.GetThreadChannel(link.ThreadId);
        if(thread?.ParentChannel is not SocketForumChannel forum||forum.Id!=link.ForumId)return false;
        var member=user.GetPermissions(forum);var bot=user.Guild.CurrentUser.GetPermissions(forum);
        var threadMember=user.GetPermissions(thread);var threadBot=user.Guild.CurrentUser.GetPermissions(thread);
        return member.ViewChannel&&member.ReadMessageHistory&&bot.ViewChannel&&bot.ReadMessageHistory&&
            threadMember.ViewChannel&&threadMember.ReadMessageHistory&&threadBot.ViewChannel&&threadBot.ReadMessageHistory;
    }
    public static BookPostLink[] FindVisible(CommunityStore store,SocketGuildUser viewer,Book book)
        {
        var s=store.ReadIntegrations();
        return s.Club.LinkedDiscovery?ConnectedContentRules.Candidates(s,viewer.Guild.Id,book.Title,book.Author,book.Isbn).Where(x=>CanSee(viewer,x)).ToArray():[];
    }

    public static async Task LinkAsync(CommunityStore store,SocketGuildUser actor,string url,ConnectedBook book)
    {
        if(!actor.GuildPermissions.ManageGuild)throw new ArgumentException("Brak dostępu.");
        var (guild,threadId)=ConnectedContentRules.ParsePostUrl(url);
        if(guild!=actor.Guild.Id||actor.Guild.GetThreadChannel(threadId)?.ParentChannel is not SocketForumChannel forum)
            throw new ArgumentException("Post niedostępny na tym serwerze. Otwórz istniejący post i spróbuj ponownie.");
        var settings=store.ReadIntegrations();
        var slots=ServerIntegrationRules.Definitions.Where(x=>ConnectedContentRules.IsBookForum(x.Slot)&&settings.Get(x.Slot)==forum.Id).ToArray();
        if(slots.Length!=1)throw new ArgumentException("Powiąż forum z dokładnie jedną integracją książkową.");
        var link=new BookPostLink(slots[0].Slot,guild,forum.Id,threadId,book);
        if(!CanSee(actor,link))throw new ArgumentException("Brak dostępu do postu.");
        await store.ChangeAuditedAsync(actor.Id,"powiązanie książki",threadId.ToString(),d=>{ConnectedContentRules.Link(d.Integrations,link,guild);return true;});
    }
    public static async Task<bool> UnlinkAsync(CommunityStore store,SocketGuildUser actor,string url)
    {
        if(!actor.GuildPermissions.ManageGuild)throw new ArgumentException("Brak dostępu.");
        var (guild,threadId)=ConnectedContentRules.ParsePostUrl(url);
        if(guild!=actor.Guild.Id)throw new ArgumentException("Post należy do innego serwera.");
        return await store.ChangeAuditedAsync(actor.Id,"usunięcie powiązania książki",threadId.ToString(),d=>ConnectedContentRules.Unlink(d.Integrations,guild,threadId));
    }
}
