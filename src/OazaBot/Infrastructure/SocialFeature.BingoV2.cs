using Discord;
using Discord.WebSocket;

namespace OazaBot.Infrastructure;

public sealed record BingoTemplate(string Key, string Name, string Categories);
public sealed record BingoPalette(string Background, string Empty, string Filled, string Accent, string Text, string Muted, string Heading);
public static class BingoV2Rules
{
    public static IReadOnlyList<BingoTemplate> Templates
    {
        get;
    } = Array.AsReadOnly(new BingoTemplate[]{
        new("custom","Własna plansza",""),
        new("general","Różnorodne lektury • 3×3","Debiut\nKsiążka spoza ulubionego gatunku\nPolski autor\nKsiążka polecona przez znajomego\nStarsza niż 20 lat\nKsiążka z biblioteki\nAdaptacja filmowa\nTytuł jednowyrazowy\nKsiążka z własnego TBR"),
        new("fantasy","Fantastyka • 3×3","Magia\nPodróż między światami\nNieoczywisty bohater\nMity i legendy\nFantastyka polskiego autora\nKsiążka z intrygami politycznymi\nPotwory lub niezwykłe stworzenia\nMiasto jako miejsce akcji\nFantastyka z elementami grozy"),
        new("wide","Rok z książkami • 5×5","Debiut\nKlasyka\nPolski autor\nKsiążka w tłumaczeniu\nOpowiadania\nPowieść historyczna\nFantastyka\nKryminał\nReportaż\nBiografia\nKsiążka spoza ulubionego gatunku\nKsiążka polecona przez znajomego\nKsiążka z biblioteki\nKsiążka z własnego TBR\nAdaptacja filmowa\nTytuł jednowyrazowy\nMniej niż 200 stron\nWięcej niż 500 stron\nAkcja w innym kraju\nNietypowy narrator\nKsiążka z humorem\nMotyw przyjaźni\nMotyw podróży\nKsiążka o naturze\nPiękna okładka")
    });
    public static BingoTemplate Template(string key) => Templates.SingleOrDefault(x => x.Key == key) ?? throw new ArgumentException("Nieznany szablon.");
    public static bool ValidTheme(string theme) => theme is "oasis" or "night" or "paper";
    public static BingoPalette Palette(string? theme) => theme switch
    {
        "night" => new("#171827", "#2b3045", "#414c6c", "#c5b5f5", "#f8f6ff", "#d5d8ed", "#e3d8ff"),
        "paper" => new("#f4efe3", "#e6decb", "#d2e1cd", "#9e642e", "#242d26", "#43564a", "#523c27"),
        "oasis" => new("#18232b", "#33434c", "#3f645e", "#d6a34a", "#ffffff", "#e1e9ed", "#f5d894"),
        _ => new("#18232b", "#33434c", "#3f645e", "#d6a34a", "#ffffff", "#e1e9ed", "#f5d894")
    };
    public static int Create(CommunityData d, string name, string categories, DateOnly start, DateOnly end, string theme, DateOnly today)
    {
        if (!d.Integrations.Club.AdvancedBingo)
            throw new ArgumentException("Rozbudowane bingo jest wyłączone.");
        name = name.Trim();
        if (name.Length is < 1 or > 100 || name.Any(char.IsControl) || !ValidTheme(theme) || !ChallengeV2Rules.ValidPeriod(start, end, today))
            throw new ArgumentException("Nieprawidłowa nazwa, motyw lub okres.");
        if (categories.Replace("\r", "").Split('\n').Any(x => x.Any(char.IsControl)))
            throw new ArgumentException("Kategorie nie mogą zawierać znaków sterujących.");
        var id = SocialRules.CreateBoard(d, name, categories, start, end);
        int k = d.Social.Boards.FindIndex(x => x.Id == id);
        d.Social.Boards[k] = d.Social.Boards[k] with
        {
            Theme = theme
        };
        return id;
    }
    public static string Status(BingoBoard b, DateOnly today) => b.Closed || b.End < today ? "ended" : b.Start > today ? "upcoming" : "active";
    public static BingoBoard[] Filter(IEnumerable<BingoBoard> boards, string filter, DateOnly today)
    {
        if (filter is not ("all" or "active" or "upcoming" or "ended"))
            throw new ArgumentException("Nieznany filtr.");
        return boards.Where(b => filter == "all" || Status(b, today) == filter).OrderByDescending(b => b.Id).ToArray();
    }
    public static bool SameBook(BingoEntry e, Book b) => e.BookId == b.Id ||
        BookIdentity.Normalize(e.Title) == BookIdentity.Normalize(b.Title) && BookIdentity.Normalize(e.Author) == BookIdentity.Normalize(b.Author);
    public static Book[] AvailableBooks(BingoBoard board, ulong owner, int cell, IEnumerable<Book> books, IEnumerable<BingoEntry> entries, DateOnly today)
    {
        if (board.Closed || today < board.Start || today > board.End || cell < 0 || cell >= board.Categories.Length)
            return [];
        var used = entries.Where(x => x.Board == board.Id && x.Owner == owner && x.Cell != cell).ToArray();
        return books.Where(b => b.Owner == owner && SocialRules.FinishedIn(b, board.Start, today < board.End ? today : board.End) && !used.Any(e => SameBook(e, b))).ToArray();
    }
    public static string Grid(BingoBoard board, IEnumerable<BingoEntry> entries)
    {
        var n = board.Categories.Length == 9 ? 3 : 5;
        var cells = entries.Where(x => x.Board == board.Id).Select(x => x.Cell).ToHashSet();
        return string.Join("\n", Enumerable.Range(0, n).Select(row => string.Join(" ", Enumerable.Range(0, n).Select(col => cells.Contains(row * n + col) ? "🟩" : "⬜"))));
    }
}
public sealed partial class SocialFeature
{
    private async Task BingoTemplates(SocketInteraction i, SocketGuildUser u)
    {
        RequireAdmin(u);
        if (!store.ReadIntegrations().Club.AdvancedBingo)
            throw new ArgumentException("Rozbudowane bingo jest wyłączone.");
        var b = Back(u, "bingo");
        Select(b, u, "boardtemplate", "Wybierz szablon", BingoV2Rules.Templates.Select(x => (x.Name, x.Key, (string?)null)));
        await Show(i, "🎲 Kreator Bingo 2.0", "Wybierz gotowy zestaw kategorii lub pustą planszę. Kategorie, nazwa, okres i motyw będą edytowalne przed zapisaniem.", b);
    }
    private async Task OpenBingoTemplate(SocketMessageComponent c, SocketGuildUser u, string key)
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
    private async Task SaveAdvancedBoard(SocketModal m, SocketGuildUser u, Func<string, string> get)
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
}
