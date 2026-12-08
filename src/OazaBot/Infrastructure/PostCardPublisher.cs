using Discord;
using Discord.WebSocket;
using System.Net;

namespace OazaBot.Infrastructure;

public sealed record PostCardReservation(ulong GuildId, ulong ThreadId, string Fingerprint, string Token)
{
    public string Marker => $"OazaBot • książka w poście • {GuildId} • {ThreadId} • {Token}";
}
public sealed record PostCardReference(ulong GuildId, ulong ThreadId, ulong MessageId, string Token);
public static class PostCardRules
{
    public const int Limit = 500;
    public static bool Eligible(ServerIntegrations s, PostCardReservation p)
        => s.Club.ThreadBookCards && s.BookPosts.TryGetValue(p.ThreadId, out var link) &&
          ConnectedContentRules.IsCurrent(s, link, p.GuildId) && ConnectedContentService.Fingerprint(link) == p.Fingerprint;
    public static bool Reserve(ServerIntegrations s, PostCardReservation p)
    {
        if (!Eligible(s, p) || s.PostCards.ContainsKey(p.ThreadId) || s.PendingPostCards.ContainsKey(p.ThreadId) ||
            s.PostCards.Count + s.PendingPostCards.Count >= Limit)
            return false;
        s.PendingPostCards.Add(p.ThreadId, p);
        return true;
    }
    public static bool Complete(ServerIntegrations s, PostCardReservation p, ulong messageId)
    {
        if (messageId == 0 || s.PendingPostCards.GetValueOrDefault(p.ThreadId) != p || s.PostCards.ContainsKey(p.ThreadId))
            return false;
        s.PostCards.Add(p.ThreadId, new(p.GuildId, p.ThreadId, messageId, p.Token));
        s.PendingPostCards.Remove(p.ThreadId);
        return true;
    }
    public static string Marker(PostCardReference r) => $"OazaBot • książka w poście • {r.GuildId} • {r.ThreadId} • {r.Token}";
    public static bool IsOwned(string marker, ulong bot, ulong author, IEnumerable<string?> footers)
        => bot != 0 && author == bot && footers.Any(x => x == marker);
    public static bool CanPublish(bool enabled, bool libraryAllowed, bool admin, ulong actor, ulong owner)
        => enabled && libraryAllowed && actor != 0 && (admin || actor == owner);
}
public sealed class PostCardPublisher(CommunityStore store, ulong guildId)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static bool Allowed(CommunityData d, SocketGuildUser actor, SocketThreadChannel thread)
        => PostCardRules.CanPublish(d.Integrations.Club.ThreadBookCards,
            FeatureAccessService.Evaluate(d.Access, Feature.Library, (IGuildUser)actor).Allowed, FeatureAccessService.IsAdmin(actor), actor.Id, ((IThreadChannel)thread).OwnerId);
    private static bool Writable(SocketGuildUser actor, SocketThreadChannel thread, BookPostLink link)
    {
        var bot = actor.Guild.CurrentUser.GetPermissions(thread);
        return !thread.IsArchived && !thread.IsLocked && ConnectedContentService.CanSee(actor, link) && bot.SendMessagesInThreads && bot.EmbedLinks;
    }
    public BookPostLink RequirePublishable(SocketGuildUser actor, ulong threadId)
    {
        var d = store.Read(x => x);
        if (actor.Guild.Id != guildId || actor.Guild.GetThreadChannel(threadId) is not { } thread ||
            !Allowed(d, actor, thread) || !d.Integrations.BookPosts.TryGetValue(threadId, out var link) ||
            !ConnectedContentRules.IsCurrent(d.Integrations, link, guildId) || !Writable(actor, thread, link))
            throw new ArgumentException("Karta wymaga powiązanego, dostępnego postu, zgody administratora i uprawnień autora lub administratora.");
        return link;
    }
    private static Embed Render(BookPostLink link, string marker) => new EmbedBuilder().WithAuthor("📚 Książka w tym poście")
        .WithTitle(BookIdentity.Clip(link.Book.Title, 256)).WithDescription(BookIdentity.Clip(link.Book.Author, 120) +
            (link.Book.Isbn is { } isbn ? $"\nISBN: {isbn}" : "")).WithColor(new Color(0xD6A34A)).WithFooter(marker).Build();
    private static MessageComponent Buttons(BookPostLink link, bool enabled) => enabled ?
        new ComponentBuilder().WithButton("Zobacz książkę", $"postcard:{link.ThreadId}:{ConnectedContentService.Fingerprint(link)}", ButtonStyle.Primary).Build() :
        new ComponentBuilder().Build();
    private static async Task<IUserMessage?> Fetch(SocketThreadChannel thread, ulong id)
    {
        try
        {
            return await ((IMessageChannel)thread).GetMessageAsync(id, CacheMode.AllowDownload) as IUserMessage;
        }
        catch (Discord.Net.HttpException ex) when (ex.HttpCode == HttpStatusCode.NotFound) { return null; }
    }
    public async Task<string> PublishAsync(SocketGuildUser actor, ulong threadId, string fingerprint)
    {
        await _gate.WaitAsync();
        try
        {
            var link = RequirePublishable(actor, threadId);
            if (ConnectedContentService.Fingerprint(link) != fingerprint)
                throw new ArgumentException("Powiązanie zmieniło się. Otwórz aktualny panel.");
            var thread = actor.Guild.GetThreadChannel(threadId)!;
            var s = store.ReadIntegrations();
            if (s.PendingPostCards.ContainsKey(threadId))
                return "Poprzednia publikacja wymaga odzyskania przez administratora.";
            var p = new PostCardReservation(guildId, threadId, fingerprint, Guid.NewGuid().ToString("N"));
            if (s.PostCards.TryGetValue(threadId, out var previous))
            {
                if (previous.GuildId != guildId || previous.ThreadId != threadId)
                    return "Nieprawidłowy zapis karty.";
                var message = await Fetch(thread, previous.MessageId);
                if (message is null || !PostCardRules.IsOwned(PostCardRules.Marker(previous), actor.Guild.CurrentUser.Id, message.Author.Id, message.Embeds.Select(x => x.Footer?.Text)))
                    return "Nie znaleziono zapisanej karty bota. Nie utworzono duplikatu.";
                if (!store.Read(d => Allowed(d, actor, thread) && Writable(actor, thread, link) && PostCardRules.Eligible(d.Integrations, p) && d.Integrations.PostCards.GetValueOrDefault(threadId) == previous))
                    return "Konfiguracja lub powiązanie zmieniły się.";
                await message.ModifyAsync(m => { m.Content = ""; m.Embed = Render(link, PostCardRules.Marker(previous)); m.Components = Buttons(link, store.ReadIntegrations().Club.PostLibraryShortcut); m.AllowedMentions = AllowedMentions.None; });
                return "Odświeżono istniejącą kartę.";
            }
            if (!await store.ChangeAsync(d => Allowed(d, actor, thread) && Writable(actor, thread, link) && PostCardRules.Reserve(d.Integrations, p)))
                return "Publikacja niedostępna (konfiguracja, stan postu lub limit kart).";
            var sent = await thread.SendMessageAsync(embed: Render(link, p.Marker), components: Buttons(link, s.Club.PostLibraryShortcut), allowedMentions: AllowedMentions.None);
            var ok = await store.ChangeAsync(d => PostCardRules.Complete(d.Integrations, p, sent.Id));
            return ok ? "Opublikowano kartę w istniejącym poście." : $"Wysłano wiadomość {sent.Id}; zapis wymaga odzyskania.";
        }
        finally { _gate.Release(); }
    }
    public async Task<string> RecoverAsync(SocketGuildUser actor, string url, string value)
    {
        await _gate.WaitAsync();
        try
        {
            if (actor.Guild.Id != guildId || !FeatureAccessService.IsAdmin(actor))
                throw new ArgumentException("Brak uprawnień.");
            var (guild, threadId) = ConnectedContentRules.ParsePostUrl(url);
            if (guild != guildId)
                throw new ArgumentException("Post należy do innego serwera.");
            var p = store.ReadIntegrations().PendingPostCards.GetValueOrDefault(threadId);
            if (p is null)
                return "Nie ma oczekującej rezerwacji.";
            if (p.GuildId != guildId || p.ThreadId != threadId)
                throw new ArgumentException("Nieprawidłowa rezerwacja.");
            if (value == "USUŃ")
            {
                var cleared = await store.ChangeAuditedAsync(actor.Id, "Zwolnienie rezerwacji karty postu", threadId.ToString(), d => d.Integrations.PendingPostCards.GetValueOrDefault(threadId) == p && d.Integrations.PendingPostCards.Remove(threadId));
                return cleared ? "Zwolniono rezerwację. Nie usunięto żadnej wiadomości." : "Rezerwacja zmieniła się.";
            }
            if (!ulong.TryParse(value, out var id) || id == 0)
                throw new ArgumentException("Podaj ID wiadomości albo USUŃ po sprawdzeniu postu.");
            if (actor.Guild.GetThreadChannel(threadId) is not { } thread || !actor.GetPermissions(thread).ViewChannel || !actor.GetPermissions(thread).ReadMessageHistory)
                throw new ArgumentException("Otwórz post z rezerwacją i sprawdź dostęp.");
            var message = await Fetch(thread, id);
            if (message is null || !PostCardRules.IsOwned(p.Marker, actor.Guild.CurrentUser.Id, message.Author.Id, message.Embeds.Select(x => x.Footer?.Text)))
                throw new ArgumentException("Wiadomość nie odpowiada rezerwacji.");
            var ok = await store.ChangeAuditedAsync(actor.Id, "Odzyskanie karty postu", threadId.ToString(), d => PostCardRules.Complete(d.Integrations, p, id));
            return ok ? "Odzyskano publikację." : "Rezerwacja zmieniła się.";
        }
        finally { _gate.Release(); }
    }
}
