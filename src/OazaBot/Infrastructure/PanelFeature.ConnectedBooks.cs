using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.DiscordTransport.Components;

namespace OazaBot.Infrastructure;

public sealed partial class PanelFeature
{
    private readonly PostCardPublisher _postCards = new(store, settings.GuildId);
    public const string PublishPostCardCommand = "Opublikuj kartę książki";
    public static MessageCommandBuilder PublishConnectedBookCommand() => new MessageCommandBuilder().WithName(PublishPostCardCommand);
    public async Task OpenPostCardPublishAsync(SocketMessageCommand command)
    {
        try
        {
            if (!Authorized(command, out var user) || command.Data.Name != PublishPostCardCommand ||
                command.Data.Message.Channel is not SocketThreadChannel thread || thread.Guild.Id != user.Guild.Id)
                throw new ArgumentException("Użyj tej aplikacji w istniejącym powiązanym poście.");
            var link = _postCards.RequirePublishable(user, thread.Id);
            var b = Back(user, "books").WithButton("Opublikuj / odśwież", Uid(user, "publishpost." + thread.Id + "." + ConnectedContentService.Fingerprint(link)), ButtonStyle.Success, row: 0);
            await command.RespondAsync(embed: EmbedFor("📚 Karta książki", $"**{link.Book.Title}** — {link.Book.Author}\n\nPotwierdź publikację widoczną dla uczestników tego wątku. Bot nie zmieni treści Twojego postu."), components: PanelRows.Build(b), ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex) { await Error(command, ex); }
    }
    public async Task OpenPublicPostCardAsync(SocketMessageComponent component)
    {
        try
        {
            if (!Authorized(component, out var user))
                throw new ArgumentException("Brak dostępu.");
            var p = component.Data.CustomId.Split(':');
            if (p.Length != 3 || !ulong.TryParse(p[1], out var id) || p[2].Length != 24 || component.Channel.Id != id)
                throw new ArgumentException("Nieaktualna karta.");
            var s = store.ReadIntegrations();
            if (!s.Club.ThreadBookCards || !s.PostCards.TryGetValue(id, out var card) || card.GuildId != user.Guild.Id || card.ThreadId != id ||
                card.MessageId != component.Message.Id || !PostCardRules.IsOwned(PostCardRules.Marker(card), user.Guild.CurrentUser.Id, component.Message.Author.Id, component.Message.Embeds.Select(x => x.Footer?.Text)))
                throw new ArgumentException("Karta jest niedostępna.");
            var link = ConnectedContentService.ReadablePost(store, user, id, p[2]);
            var (embed, components) = ReadablePostPanel(user, link);
            await component.RespondAsync(embed: embed, components: components, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex) { await Error(component, ex); }
    }
    public const string LinkMessageCommand = "Powiąż post z książką";
    public const string ViewBookMessageCommand = "Zobacz książkę w poście";
    public static MessageCommandBuilder ViewConnectedBookCommand() => new MessageCommandBuilder().WithName(ViewBookMessageCommand);
    public async Task OpenReadablePostAsync(SocketMessageCommand command)
    {
        try
        {
            if (!Authorized(command, out var user) || command.Data.Name != ViewBookMessageCommand ||
                command.Data.Message.Channel is not SocketThreadChannel thread || thread.Guild.Id != user.Guild.Id)
                throw new ArgumentException("Użyj tej aplikacji w powiązanym poście na forum książkowym.");
            var link = ConnectedContentService.ReadablePost(store, user, thread.Id);
            var (embed, components) = ReadablePostPanel(user, link);
            await command.RespondAsync(embed: embed, components: components, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex) { await Error(command, ex); }
    }
    private static (Embed, MessageComponent) ReadablePostPanel(SocketGuildUser user, BookPostLink link)
    {
        var b = Back(user, "books").WithButton("Chcę przeczytać", Uid(user, "posttbr." + link.ThreadId + "." + ConnectedContentService.Fingerprint(link)), ButtonStyle.Success, row: 0);
        return (EmbedFor("📚 Książka w tym poście", $"**{link.Book.Title}** — {link.Book.Author}" +
            (link.Book.Isbn is { } isbn ? $"\nISBN: {isbn}" : "") + "\n\nDodaj do swojej listy lektur. Nie zmienisz posta ani istniejącego statusu książki."), PanelRows.Build(b));
    }
    public static MessageCommandBuilder ConnectedBookCommand() => new MessageCommandBuilder().WithName(LinkMessageCommand);
    public async Task OpenConnectedPostAsync(SocketMessageCommand command)
    {
        try
        {
            if (!Authorized(command, out var user) || command.Data.Name != LinkMessageCommand ||
                command.Data.Message.Channel is not SocketThreadChannel thread || thread.Guild.Id != user.Guild.Id)
                throw new ArgumentException("Użyj tej aplikacji we własnym poście na skonfigurowanym forum książkowym.");
            var link = ConnectedContentService.OwnPost(store, user, thread.Id);
            var (embed, components) = ConnectedPostPanel(user, thread.Id, link);
            await command.RespondAsync(embed: embed, components: components, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex) { await Error(command, ex); }
    }
    private static (Embed, MessageComponent) ConnectedPostPanel(SocketGuildUser user, ulong threadId, BookPostLink? link, string? result = null)
    {
        var b = Back(user, "books");
        if (link is null)
            b.WithButton("Powiąż książkę", Uid(user, "connectpost." + threadId), ButtonStyle.Success, row: 0);
        else
            b.WithButton("Odłącz książkę", Uid(user, "disconnectpost." + threadId), ButtonStyle.Danger, row: 0);
        return (EmbedFor("📚 Książka w tym poście", (link is null ? "Ten post nie ma jeszcze powiązanej książki." : $"Powiązana książka: **{link.Book.Title}** — {link.Book.Author}") +
            "\n\nZmiana dotyczy tylko powiązania, nie treści postu ani Twojej biblioteczki." + (result is null ? "" : "\n\n" + result)), PanelRows.Build(b));
    }
    // The title, channel and creator are presentation-only. Do not copy creator identifiers to the store.
    private static string DiscussionDescription(SocketGuildUser user, BookPostLink link)
    {
        var thread = user.Guild.GetThreadChannel(link.ThreadId);
        var ownerId = thread is null ? 0UL : ((IThreadChannel)thread).OwnerId;
        var owner = ownerId == 0 ? null : user.Guild.GetUser(ownerId);
        var label = DiscordText.Safe(DiscordText.Clip(thread?.Name ?? ServerIntegrationRules.Definition(link.Slot).Label, 56));
        var author = owner is null ? "autor niedostępny" : DiscordText.Safe(DiscordText.Clip(owner.DisplayName, 32));
        var time = DateTimeOffset.FromUnixTimeMilliseconds((long)(link.ThreadId >> 22) + 1420070400000L);
        var forum = DiscordText.Safe(DiscordText.Clip(thread?.ParentChannel?.Name ?? ServerIntegrationRules.Definition(link.Slot).Label, 24));
        return $"[{label}]({link.Url}) • {forum} • {author} • <t:{time.ToUnixTimeSeconds()}:d>";
    }

    private async Task SearchDiscussionsAsync(SocketModal modal, SocketGuildUser user, string query, string creator)
    {
        FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)user);
        var settings = store.ReadIntegrations();
        if (!settings.Club.LinkedDiscovery)
            throw new ArgumentException("Wyszukiwanie powiązanych dyskusji jest wyłączone.");
        var normalizedCreator = BookIdentity.Normalize(creator);
        bool Visible(BookPostLink link)
        {
            if (!ConnectedContentService.CanSee(user, link))
                return false;
            if (normalizedCreator.Length == 0)
                return true;
            var thread = user.Guild.GetThreadChannel(link.ThreadId);
            if (thread is null)
                return false;
            var ownerId = ((IThreadChannel)thread).OwnerId;
            var owner = user.Guild.GetUser(ownerId);
            return ownerId.ToString() == normalizedCreator || owner is not null &&
                (BookIdentity.Normalize(owner.DisplayName).Contains(normalizedCreator, StringComparison.Ordinal) ||
                 BookIdentity.Normalize(owner.Username).Contains(normalizedCreator, StringComparison.Ordinal));
        }

        var references = await new BookDiscussionService(store).FindAsync(user, query, creator);
        settings = store.ReadIntegrations();
        var matches = ConnectedContentRules.Search(settings, user.Guild.Id, query, Visible);
        int limit = references.Length > 0 ? 2 : 5;
        var body = matches.Length == 0 ? (references.Length == 0 ? "Nie znaleziono dostępnych, jawnie powiązanych dyskusji." : "Brak powiązanych postów na forach.") :
            string.Join("\n\n", matches.Take(limit).Select(link =>
                "**" + DiscordText.Safe(DiscordText.Clip(link.Book.Title, 100)) + "** — " +
                DiscordText.Safe(DiscordText.Clip(link.Book.Author, 70)) + "\n" + DiscussionDescription(user, link)));
        if (matches.Length > limit)
            body += $"\n\nPokazano {limit} z {matches.Length}. Zawęź tytuł lub autora postu.";
        if (references.Length > 0)
            body += "\n\n**Wiadomości i wątki (do 5 wyników)**\n" + string.Join("\n", references.Select(x => ReferenceDescription(user, x, true)));
        body += "\n\nAutor oznacza autora wiadomości lub twórcę wątku, nie wszystkich uczestników. Wyniki nie obejmują treści wiadomości; mogą prowadzić do spoilerów.";
        if (!store.ReadIntegrations().Club.LinkedDiscovery)
            throw new ArgumentException("Wyszukiwanie zostało wyłączone.");
        await Finish(modal, EmbedFor("🔎 Powiązane dyskusje", body), PanelRows.Build(Back(user, "books")));
    }

    private async Task ShelfDiscussionsAsync(SocketMessageComponent component, SocketGuildUser user, string shelf, int page)
    {
        if (shelf is not ("planowana" or "czytana" or "all"))
            throw new ArgumentException("Nieznana półka.");
        if (!FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Library, (IGuildUser)user).Allowed || !store.ReadIntegrations().Club.ShelfDiscussionDiscovery)
            throw new ArgumentException("Odkrywanie dyskusji jest wyłączone lub niedostępne.");
        await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
        var books = await library.ReadAsync(user.Id, d => d.Books.ToArray());
        var settings = store.ReadIntegrations();
        if (!settings.Club.ShelfDiscussionDiscovery || !FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Library, (IGuildUser)user).Allowed)
            throw new ArgumentException("Odkrywanie dyskusji jest niedostępne.");
        var matches = ConnectedContentRules.Discover(settings, user.Guild.Id, user.Id, books, shelf, link => ConnectedContentService.CanSee(user, link));
        const int size = 5;
        page = Math.Clamp(page, 0, Math.Max(0, (matches.Length - 1) / size));
        var b = Back(user, "books");
        var menu = new SelectMenuBuilder().WithCustomId(Uid(user, "discussionshelf")).WithPlaceholder("Wybierz półkę")
            .AddOption("Chcę przeczytać", "planowana", isDefault: shelf == "planowana")
            .AddOption("Czytam", "czytana", isDefault: shelf == "czytana")
            .AddOption("Wszystkie moje książki", "all", isDefault: shelf == "all");
        b.WithSelectMenu(menu, row: 0);
        b.WithButton("◀ Poprzednia", Uid(user, "discussions." + shelf + "." + Math.Max(0, page - 1)), disabled: page == 0, row: 1)
            .WithButton("Następna ▶", Uid(user, "discussions." + shelf + "." + (page + 1)), disabled: (page + 1) * size >= matches.Length, row: 1);
        var body = matches.Length == 0 ? "Nie znaleziono dostępnych, powiązanych postów dla tej półki. Powiązania tworzą autorzy postów lub administratorzy." :
            string.Join("\n\n", matches.Skip(page * size).Take(size).Select(x => $"**{DiscordText.Safe(DiscordText.Clip(x.Book.Title, 120))}** — {DiscordText.Safe(DiscordText.Clip(x.Book.Author, 80))}\n{DiscussionDescription(user, x.Link)}"));
        body += "\n\n" + (matches.Length == 0 ? "" : "Posty: " + matches.Length + " • Strona " + (page + 1) + "/" + ((matches.Length + size - 1) / size) + "\n") + "Wyniki są prywatne. Bot nie analizuje treści dyskusji; mogą zawierać spoilery.";
        await Finish(component, EmbedFor("🌴 Dyskusje do moich lektur", body), PanelRows.Build(b));
    }
    private static string ReferenceDescription(SocketGuildUser user, BookDiscussionReference reference, bool showBook = false)
    {
        var channel = user.Guild.GetThreadChannel(reference.ChannelId) as SocketGuildChannel ?? user.Guild.GetChannel(reference.ChannelId);
        var owner = user.Guild.GetUser(reference.Owner);
        var label = DiscordText.Safe(DiscordText.Clip(channel?.Name ?? "Kanał", 28));
        var author = DiscordText.Safe(DiscordText.Clip(owner?.DisplayName ?? "autor niedostępny", 24));
        var date = DateTimeOffset.FromUnixTimeMilliseconds((long)((reference.MessageId == 0 ? reference.ChannelId : reference.MessageId) >> 22) + 1420070400000L);
        var book = showBook ? DiscordText.Safe(DiscordText.Clip(reference.Book.Title, 40)) + " • " : "";
        return $"{book}[{(reference.MessageId == 0 ? "Wątek" : "Wiadomość")}: {label}]({reference.Url}) • {author} • <t:{date.ToUnixTimeSeconds()}:d>";
    }

    private async Task<bool> HandleConnectedPostAsync(SocketMessageComponent component, SocketGuildUser user, string[] a)
    {
        if (await HandleReferencePickerAsync(component, user, a))
            return true;
        if (a[0] is "bookreferences" or "booklinkreference")
        {
            if (a.Length != 2 || !int.TryParse(a[1], out var bookId))
                throw new ArgumentException("Otwórz aktualny panel.");
            FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)user);
            if (a[0] == "booklinkreference")
            {
                if (!store.ReadIntegrations().Club.AuthorBookLinks)
                    throw new ArgumentException("Powiązywanie jest wyłączone.");
                await component.RespondWithModalAsync(new ModalBuilder().WithTitle("Powiąż z tą książką").WithCustomId(Mid(user, "booklinkreference." + bookId))
                    .AddTextInput("Odnośnik do wiadomości lub wątku", "url", maxLength: 200).Build());
                return true;
            }
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
            var book = await library.GetAsync(user.Id, bookId) ?? throw new ArgumentException("Książka niedostępna.");
            var matches = await new BookDiscussionService(store).FindAsync(user, "", "", ConnectedBook.Create(book.Title, book.Author, book.Isbn));
            var body = matches.Length == 0 ? "Nie znaleziono dostępnych powiązań wiadomości i wątków." :
                string.Join("\n\n", matches.Select(x => ReferenceDescription(user, x)));
            body += "\n\nDo 5 zweryfikowanych wyników. Treści wiadomości nie są przechowywane; wyniki mogą zawierać spoilery.";
            await Finish(component, EmbedFor("Powiązane wiadomości i wątki", body), PanelRows.Build(Back(user, "books")));
            return true;
        }
        if (a[0] == "publishpost")
        {
            if (a.Length != 3 || !ulong.TryParse(a[1], out var postId) || postId == 0 || a[2].Length != 24)
                throw new ArgumentException("Otwórz aktualny panel.");
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
            var result = await _postCards.PublishAsync(user, postId, a[2]);
            await Result(component, user, "books", result);
            return true;
        }
        if (a[0] == "discussionshelf")
        {
            if (a.Length != 1)
                throw new ArgumentException("Otwórz aktualny panel.");
            await ShelfDiscussionsAsync(component, user, component.Data.Values.SingleOrDefault() ?? "", 0);
            return true;
        }
        if (a[0] == "discussions")
        {
            if (a.Length != 3 || !int.TryParse(a[2], out var page))
                throw new ArgumentException("Otwórz aktualny panel.");
            await ShelfDiscussionsAsync(component, user, a[1], page);
            return true;
        }
        if (a[0] == "posttbr")
        {
            if (a.Length != 3 || !ulong.TryParse(a[1], out var threadId) || threadId == 0 || a[2].Length != 24)
                throw new ArgumentException("Otwórz aktualny panel.");
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
            var readable = ConnectedContentService.ReadablePost(store, user, threadId, a[2]);
            var added = await library.ChangeAsync(user.Id, d => ConnectedContentService.AddToTbr(d, user.Id, readable.Book));
            var (be, bc) = await RenderBookDetail(user, added.Id, added.Added ? "Dodano do listy Chcę przeczytać." : "Książka już była w Twojej biblioteczce; jej status i postęp pozostają bez zmian.");
            await Finish(component, be, bc);
            return true;
        }
        if (a[0] is not ("connectpost" or "disconnectpost"))
            return false;
        if (a.Length != 2 || !ulong.TryParse(a[1], out var id) || id == 0)
            throw new ArgumentException("Otwórz aktualny panel.");
        var link = ConnectedContentService.OwnPost(store, user, id);
        if (a[0] == "connectpost")
        {
            if (link is not null)
                throw new ArgumentException("Post ma już powiązanie. Najpierw je odłącz.");
            await component.RespondWithModalAsync(new ModalBuilder().WithTitle("Powiąż post z książką").WithCustomId(Mid(user, "connectpost." + id))
                .AddTextInput("Tytuł", "title", maxLength: 180)
                .AddTextInput("Autor", "author", maxLength: 120)
                .AddTextInput("ISBN (opcjonalnie)", "isbn", required: false, maxLength: 30).Build());
            return true;
        }
        await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
        var removed = await ConnectedContentService.UnlinkOwnAsync(store, user, $"https://discord.com/channels/{user.Guild.Id}/{id}");
        var (embed, components) = ConnectedPostPanel(user, id, ConnectedContentService.OwnPost(store, user, id), removed ? "Odłączono książkę." : "Nie było powiązania.");
        await Finish(component, embed, components);
        return true;
    }
    private async Task ConnectPostModalAsync(SocketModal modal, SocketGuildUser user, string[] a, Func<string, string> get)
    {
        if (a.Length != 2 || !ulong.TryParse(a[1], out var id) || id == 0)
            throw new ArgumentException("Otwórz aktualny panel.");
        var book = ConnectedBook.Create(get("title"), get("author"), get("isbn"));
        await ConnectedContentService.LinkOwnAsync(store, user, $"https://discord.com/channels/{user.Guild.Id}/{id}", book);
        var (embed, components) = ConnectedPostPanel(user, id, ConnectedContentService.OwnPost(store, user, id), "Zapisano powiązanie.");
        await Finish(modal, embed, components);
    }
}
