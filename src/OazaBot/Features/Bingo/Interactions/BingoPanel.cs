using Discord;
using Discord.WebSocket;
using OazaBot.Features.Challenges;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionArguments;

namespace OazaBot.Features.Bingo.Interactions;

internal sealed class BingoPanel(CommunityStore store, BingoGraphic graphics, LibraryRepository library)
{
    private static DateOnly Today => SocialRules.Today;

    public async Task Boards(SocketInteraction i, SocketGuildUser u, int page, string filter = "all")
    {
        var advanced = store.ReadIntegrations().Club.AdvancedBingo;
        if (!advanced && filter != "all")
            throw new ArgumentException("Rozbudowane filtry są wyłączone.");
        var list = store.ReadSocial(d => BingoV2Rules.Filter(d.Social.Boards, filter, Today));
        var b = Back(u, store.ReadIntegrations().Club.CommunityDiscoveryHome ? "activities" : "home");
        if (advanced)
            Select(b, u, "bingofilter", "Filtr: " + (filter switch
            {
                "active" => "Aktywne",
                "upcoming" => "Nadchodzące",
                "ended" => "Zakończone",
                _ => "Wszystkie"
            }), new[] { ("Wszystkie", "all", (string?)null), ("Aktywne", "active", null), ("Nadchodzące", "upcoming", null), ("Zakończone", "ended", null) }, 2);
        page = Page(b, u, advanced ? "bingofilterpage." + filter : "bingopage", page, list.Length);
        Select(b, u, "boardselect", "Wybierz planszę", list.Skip(page * 20).Take(20).Select(x => (x.Name, x.Id.ToString(), (string?)$"{Day(x.Start)} – {Day(x.End)}")));
        if (Admin(u))
        {
            b.WithButton("Nowa plansza", Id(u, "boardcreate"), ButtonStyle.Success, row: 1);
            if (advanced)
                b.WithButton("Szablony i własny okres", Id(u, "boardtemplates"), ButtonStyle.Primary, row: 1);
        }
        await Show(i, "🎲 Bingo", list.Length == 0 ? "Nie ma jeszcze plansz. Organizator może utworzyć 3×3 lub 5×5." : "Wybierz planszę i uzupełnij pola ukończonymi książkami. Dopasowanie kategorii deklarujesz samodzielnie.", b);
    }
    public async Task BoardDetail(SocketInteraction i, SocketGuildUser u, int id)
    {
        var (board, entries) = store.ReadBingo(id, u.Id);
        var b = Back(u, "bingo").WithButton("Generuj grafikę", Id(u, "graphic." + id), row: 1);
        if (!board.Closed && Today >= board.Start && Today <= board.End)
        {
            Select(b, u, "cell." + id, "Wybierz pole", board.Categories.Select((x, k) => (x, k.ToString(), (string?)(entries.Any(e => e.Cell == k) ? "Uzupełnione" : "Puste"))));
        }
        if (entries.Length > 0)
            Select(b, u, "clearcell." + id, "Usuń przypisanie", entries.Select(e => (board.Categories[e.Cell], e.Cell.ToString(), (string?)e.Title)), 2);
        if (Admin(u) && !board.Closed)
            b.WithButton("Zamknij planszę", Id(u, "confirm.board." + id), ButtonStyle.Danger, row: 1);
        var body = $"{Day(board.Start)} – {Day(board.End)} • {entries.Length}/{board.Categories.Length} • Linie: {SocialRules.Lines(board, entries)}\n" + (store.ReadIntegrations().Club.AdvancedBingo || board.Theme is not null ? BingoV2Rules.Grid(board, entries) + "\n\n" : "\n") + string.Join("\n", board.Categories.Select((x, k) => $"{(entries.Any(e => e.Cell == k) ? "✓" : "□")} {Safe(x)}" + (entries.FirstOrDefault(e => e.Cell == k) is { } e ? $" — {Safe(Clip(e.Title, 60))}" : "")));
        await Show(i, "🎲 " + board.Name, body, b);
    }

    public async Task BingoTemplates(SocketInteraction i, SocketGuildUser u)
    {
        RequireAdmin(u);
        if (!store.ReadIntegrations().Club.AdvancedBingo)
            throw new ArgumentException("Rozbudowane bingo jest wyłączone.");
        var b = Back(u, "bingo");
        Select(b, u, "boardtemplate", "Wybierz szablon", BingoV2Rules.Templates.Select(x => (x.Name, x.Key, (string?)null)));
        await Show(i, "🎲 Kreator Bingo 2.0", "Wybierz gotowy zestaw kategorii lub pustą planszę. Kategorie, nazwa, okres i motyw będą edytowalne przed zapisaniem.", b);
    }
    public async Task OpenBingoTemplate(SocketMessageComponent c, SocketGuildUser u, string key)
    {
        RequireAdmin(u);
        if (!store.ReadIntegrations().Club.AdvancedBingo)
            throw new ArgumentException("Rozbudowane bingo jest wyłączone.");
        var t = BingoV2Rules.Template(key);
        var m = Modal(u, "boardadvanced", "Kreator Bingo 2.0")
            .AddTextInput("Nazwa planszy", "name", value: key == "custom" ? null : t.Name, maxLength: 100)
            .AddTextInput("9 lub 25 kategorii (po jednej wierszem)", "cells", TextInputStyle.Paragraph, value: key == "custom" ? null : t.Categories, maxLength: 2100)
            .AddTextInput("Daty od / do (RRRR-MM-DD / RRRR-MM-DD)", "period", value: $"{Today:yyyy-MM-dd} / {Today.AddDays(29):yyyy-MM-dd}", maxLength: 25);
        Choice(m, "Motyw grafiki", "theme", new[] { ("Oaza", "oasis"), ("Nocny", "night"), ("Papierowy", "paper") });
        await c.RespondWithModalAsync(m.Build());
    }
    public async Task SaveAdvancedBoard(SocketModal m, SocketGuildUser u, Func<string, string> get)
    {
        RequireAdmin(u);
        var today = Today;
        if (!ChallengeV2Rules.TryPeriod(get("period"), today, out var start, out var end))
            throw new ArgumentException("Podaj poprawny okres: RRRR-MM-DD / RRRR-MM-DD.");
        var id = await store.ChangeAuditedAsync(u.Id, "Utworzono bingo", "plansza", d =>
        {
            FeatureAccessService.Require(d.Access, Feature.Bingo, (IGuildUser)u);
            return BingoV2Rules.Create(d, get("name"), get("cells"), start, end, get("theme"), today);
        }, social: true);
        await BoardDetail(m, u, id);
    }

    public async Task OpenBoardFormAsync(SocketMessageComponent c, SocketGuildUser u)
    {
        RequireAdmin(u);
        var m = Modal(u, "boardcreate", "Kreator bingo").AddTextInput("Nazwa planszy", "name", maxLength: 100).AddTextInput("9 lub 25 kategorii (po jednej wierszem)", "cells", TextInputStyle.Paragraph, maxLength: 2100);
        Choice(m, "Początek", "start", new[] { ("Dzisiaj", "today"), ("Jutro", "tomorrow"), ("Początek miesiąca", "month"), ("Początek roku", "year") });
        Choice(m, "Czas trwania od startu", "days", new[] { ("Miesiąc", "30"), ("Kwartał", "90"), ("Pół roku", "180"), ("Rok", "365") });
        await c.RespondWithModalAsync(m.Build());
    }

    public async Task SendGraphicAsync(SocketMessageComponent c, SocketGuildUser u, int id)
    {
        var (board, entries) = store.ReadBingo(id, u.Id);
        var bytes = await graphics.BuildAsync(board, entries);
        using var stream = new MemoryStream(bytes);
        await c.FollowupWithFileAsync(stream, "bingo-oaza.svg", text: "Twoja prywatna plansza SVG (otwórz w przeglądarce).", ephemeral: true, allowedMentions: AllowedMentions.None);
        await BoardDetail(c, u, id);
    }
    public async Task AssignBookAsync(SocketInteraction c, SocketGuildUser u, int board, int cell, int bookId)
    {
        FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
        var book = await library.GetAsync(u.Id, bookId) ?? throw new ArgumentException("Książka nie istnieje.");
        await store.ChangeSocialAsync(d =>
        {
            FeatureAccessService.Require(d.Access, Feature.Library, (IGuildUser)u);
            FeatureAccessService.Require(d.Access, Feature.Bingo, (IGuildUser)u);
            SocialRules.Assign(d.Social, board, u.Id, cell, book, Today);
            return true;
        });
        await BoardDetail(c, u, board);
    }
    public async Task ClearCellAsync(SocketInteraction c, SocketGuildUser u, int id, int cell)
    {
        await store.ChangeSocialAsync(d =>
        {
            SocialRules.Board(d.Social, id);
            return d.Social.BingoEntries.RemoveAll(e => e.Board == id && e.Owner == u.Id && e.Cell == cell);
        });
        await BoardDetail(c, u, id);
    }
    public async Task SaveBoardAsync(SocketModal m, SocketGuildUser u, Func<string, string> get)
    {
        RequireAdmin(u);
        int days = Num(get("days"));
        if (days is not (30 or 90 or 180 or 365) || get("name").Length == 0)
            throw new ArgumentException("Nieprawidłowa plansza.");
        var start = get("start") switch
        {
            "today" => Today,
            "tomorrow" => Today.AddDays(1),
            "month" => new DateOnly(Today.Year, Today.Month, 1),
            "year" => new DateOnly(Today.Year, 1, 1),
            _ => throw new ArgumentException("Nieprawidłowy początek.")
        };
        var id = await store.ChangeAuditedAsync(u.Id, "Utworzono bingo", "plansza", d => SocialRules.CreateBoard(d, get("name"), get("cells"), start, start.AddDays(days - 1)), social: true);
        await BoardDetail(m, u, id);
    }
    public async Task CloseAsync(SocketGuildUser u, int id)
    {
        await store.ChangeSocialAsync(d =>
        {
            RequireAdmin(u);
            var b = SocialRules.Board(d.Social, id);
            d.Social.Boards[d.Social.Boards.FindIndex(x => x.Id == id)] = b with
            {
                Closed = true
            };
            if (Admin(u))
                CommunityStore.RecordAdmin(d, u.Id, "Zamknięcie board", id.ToString());
            return true;
        });
    }
}
