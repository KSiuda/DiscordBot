using System.Collections.Concurrent;
using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Components;
using OazaBot.DiscordTransport.Interactions;

namespace OazaBot.Infrastructure;

public sealed partial class PanelFeature
{
    public const string LinkReferenceMessageCommand = "Powiąż wiadomość z książką";
    public static MessageCommandBuilder ConnectMessageCommand() => new MessageCommandBuilder().WithName(LinkReferenceMessageCommand);

    private sealed record ReferenceChoice(int? BookId, ConnectedBook Book);
    private sealed record ReferenceSelection(ulong Owner, ulong Channel, ulong Message, ReferenceChoice[] Choices, DateTimeOffset Expires);
    private readonly ConcurrentDictionary<string, ReferenceSelection> _referenceSelections = new();
    private readonly object _referenceSelectionGate = new();

    public async Task OpenMessageReferenceAsync(SocketMessageCommand command)
    {
        try
        {
            if (!Authorized(command, out var user) || command.Data.Name != LinkReferenceMessageCommand ||
                command.Data.Message.Author.Id != user.Id)
                throw new ArgumentException("Możesz powiązać tylko własną wiadomość.");
            var channel = command.Data.Message.Channel.Id;
            var message = command.Data.Message.Id;
            new BookDiscussionService(store).RequireMessageTarget(user, channel, message);
            var b = Back(user, "books");
            var suffix = $".{channel}.{message}";
            b.WithButton("Z mojej biblioteczki", Uid(user, "refchoose.shelf" + suffix), row: 0)
                .WithButton("Z katalogu książek", Uid(user, "refchoose.catalog" + suffix), row: 0)
                .WithButton("Wpisz ręcznie", Uid(user, "refchoose.manual" + suffix), row: 1);
            await command.RespondAsync(embed: EmbedFor("Powiąż wiadomość z książką",
                "Wybierz źródło książki. Powiązanie będzie dostępne dla czytelników mających dostęp do wiadomości. Treść wiadomości nie jest zapisywana."),
                components: PanelRows.Build(b), ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex) { await Error(command, ex); }
    }

    private static (ulong Channel, ulong Message) ReferenceTarget(string[] parts, int offset)
    {
        if (parts.Length != offset + 2 || !ulong.TryParse(parts[offset], out var channel) || channel == 0 ||
            !ulong.TryParse(parts[offset + 1], out var message) || message == 0)
            throw new ArgumentException("Otwórz aktualny panel.");
        return (channel, message);
    }

    private static string ReferenceUrl(SocketGuildUser user, ulong channel, ulong message)
        => $"https://discord.com/channels/{user.Guild.Id}/{channel}/{message}";

    private async Task<bool> HandleReferencePickerAsync(SocketMessageComponent component, SocketGuildUser user, string[] a)
    {
        if (a[0] == "refchoose")
        {
            if (a.Length != 4 || a[1] is not ("shelf" or "catalog" or "manual"))
                throw new ArgumentException("Otwórz aktualny panel.");
            var (channel, message) = ReferenceTarget(a, 2);
            new BookDiscussionService(store).RequireMessageTarget(user, channel, message);
            var suffix = $".{channel}.{message}";
            if (a[1] == "manual")
            {
                await component.RespondWithModalAsync(new ModalBuilder().WithTitle("Powiąż wiadomość z książką").WithCustomId(Mid(user, "refmanual" + suffix))
                    .AddTextInput("Tytuł", "title", maxLength: 180)
                    .AddTextInput("Autor", "author", maxLength: 120)
                    .AddTextInput("ISBN (opcjonalnie)", "isbn", required: false, maxLength: 30).Build());
                return true;
            }
            await component.RespondWithModalAsync(new ModalBuilder().WithTitle(a[1] == "shelf" ? "Szukaj w mojej biblioteczce" : "Szukaj w katalogu")
                .WithCustomId(Mid(user, "refsearch." + a[1] + suffix))
                .AddTextInput("Tytuł, autor lub ISBN", "query", maxLength: 180).Build());
            return true;
        }
        if (a[0] != "refselect")
            return false;
        if (a.Length != 2 || !_referenceSelections.TryGetValue(a[1], out var selection) ||
            selection.Owner != user.Id || selection.Expires <= DateTimeOffset.UtcNow ||
            !int.TryParse(component.Data.Values.SingleOrDefault(), out var index) || index < 0 || index >= selection.Choices.Length)
            throw new ArgumentException("Wybór wygasł. Otwórz aktualny panel.");
        var service = new BookDiscussionService(store);
        service.RequireMessageTarget(user, selection.Channel, selection.Message);
        if (!_referenceSelections.TryRemove(a[1], out _))
            throw new ArgumentException("Wybór został już obsłużony.");
        await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
        var choice = selection.Choices[index];
        var book = choice.Book;
        if (choice.BookId is { } id)
        {
            var owned = await library.GetAsync(user.Id, id) ?? throw new ArgumentException("Książki nie ma już w biblioteczce.");
            book = ConnectedBook.Create(owned.Title, owned.Author, owned.Isbn);
            if (book != choice.Book)
                throw new ArgumentException("Dane książki zmieniły się. Otwórz aktualny panel.");
        }
        await service.LinkAsync(user, ReferenceUrl(user, selection.Channel, selection.Message), book);
        await Result(component, user, "books", "Powiązano wiadomość z książką. Biblioteczka pozostała bez zmian.");
        return true;
    }

    private async Task ReferenceModalAsync(SocketModal modal, SocketGuildUser user, string[] a, Func<string, string> get)
    {
        var manual = a[0] == "refmanual";
        if (!manual && (a.Length != 4 || a[1] is not ("shelf" or "catalog")))
            throw new ArgumentException("Otwórz aktualny panel.");
        var (channel, message) = ReferenceTarget(a, manual ? 1 : 2);
        var service = new BookDiscussionService(store);
        service.RequireMessageTarget(user, channel, message);
        if (manual)
        {
            await service.LinkAsync(user, ReferenceUrl(user, channel, message), ConnectedBook.Create(get("title"), get("author"), get("isbn")));
            var (embed, components) = await Render(user, "books", "Powiązano wiadomość z książką.");
            await Finish(modal, embed, components);
            return;
        }

        var query = get("query").Trim();
        if (query.Length is < 2 or > 180)
            throw new ArgumentException("Wpisz od 2 do 180 znaków.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        ReferenceChoice[] choices;
        var hint = "";
        if (a[1] == "shelf")
        {
            var normalized = BookIdentity.Normalize(query);
            var isbn = BookIdentity.Isbn(query);
            var own = await library.ReadAsync(user.Id, d => d.Books.Where(b => b.Owner == user.Id &&
                (isbn is not null && BookIdentity.Isbn(b.Isbn) == isbn ||
                 BookIdentity.Normalize(b.Title).Contains(normalized, StringComparison.Ordinal) ||
                 BookIdentity.Normalize(b.Author).Contains(normalized, StringComparison.Ordinal)))
                .OrderByDescending(b => b.Id).Take(20).ToArray(), timeout.Token);
            choices = own.Select(b => new ReferenceChoice(b.Id, ConnectedBook.Create(b.Title, b.Author, b.Isbn))).ToArray();
        }
        else
        {
            var search = await catalogUi.SearchReferenceBooksAsync(modal, query, timeout.Token);
            choices = search.Books.Where(b => !string.IsNullOrWhiteSpace(b.Title) && !string.IsNullOrWhiteSpace(b.Author))
                .Where(b => b.Title.Length <= 180 && b.Author.Length <= 120 && !b.Title.Any(char.IsControl) && !b.Author.Any(char.IsControl))
                .Select(b => new ReferenceChoice(null, ConnectedBook.Create(b.Title, b.Author, BookIdentity.Isbn(b.Isbn)))).Distinct().Take(20).ToArray();
            if (search.Unavailable.Count > 0)
                hint = "\nNiektóre źródła katalogu są chwilowo niedostępne.";
        }
        service.RequireMessageTarget(user, channel, message);
        var b = Back(user, "books");
        var suffix = $".{channel}.{message}";
        b.WithButton("Szukaj ponownie", Uid(user, "refchoose." + a[1] + suffix), row: 1)
            .WithButton("Wpisz ręcznie", Uid(user, "refchoose.manual" + suffix), row: 1);
        if (choices.Length > 0)
        {
            var key = Guid.NewGuid().ToString("N");
            lock (_referenceSelectionGate)
            {
                foreach (var old in _referenceSelections.Where(x => x.Value.Expires <= DateTimeOffset.UtcNow || x.Value.Owner == user.Id))
                    _referenceSelections.TryRemove(old.Key, out _);
                if (_referenceSelections.Count >= 200)
                    throw new ArgumentException("Wyszukiwarka jest zajęta. Spróbuj później.");
                _referenceSelections[key] = new(user.Id, channel, message, choices, DateTimeOffset.UtcNow.AddMinutes(5));
            }
            var menu = new SelectMenuBuilder().WithCustomId(Uid(user, "refselect." + key)).WithPlaceholder("Wybierz książkę");
            for (var index = 0; index < choices.Length; index++)
            {
                var book = choices[index].Book;
                menu.AddOption(Short(book.Title), index.ToString(), Short(book.Author + (book.Isbn is null ? "" : " • " + book.Isbn)));
            }
            b.WithSelectMenu(menu, row: 0);
        }
        await Finish(modal, EmbedFor("Wybierz książkę", (choices.Length == 0 ? "Nie znaleziono książek." : $"Znaleziono do {choices.Length} pasujących książek. Wybór zapisze tylko powiązanie.") + hint), PanelRows.Build(b));
    }
}
