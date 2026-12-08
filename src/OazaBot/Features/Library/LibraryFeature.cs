using System.Globalization;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.Infrastructure;

namespace OazaBot.Features.Library;

// Owner scope is supplied by the already-authorized interaction boundary.
internal sealed class LibraryFeature(CommunityStore store, LibraryRepository library)
{
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");

    private static DateTimeOffset FinishedDate(string text)
    {
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw);
        if (string.IsNullOrWhiteSpace(text))
            return local;
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date > DateOnly.FromDateTime(local.DateTime))
            throw new ArgumentException("Data ukończenia: RRRR-MM-DD, nie w przyszłości.");
        var noon = date.ToDateTime(new TimeOnly(12, 0));
        return new DateTimeOffset(noon, Warsaw.GetUtcOffset(noon));
    }
    private static int Year(ActionArgs sub) => sub.Get("rok") is null ? TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw).Year : sub.IntInRange("rok", 1900, 9999);
    private static string BookLine(Book b) => $"#{b.Id} {b.Title} — {b.Author} | {b.Status} | {(b.Pages > 0 ? $"{(b.Status == "przeczytana" ? b.Pages : b.Progress)}/{b.Pages} s." : "nieznana liczba stron")}{(b.Rating is { } r ? $" | {r}/10" : "")}";
    public async Task<string> ExecuteAsync(ActionArgs sub, ulong owner)
    {
        switch (sub.Name)
        {
            case "lista":
                var status = sub.StringValue("status");
                if (status.Length > 0)
                    status = CommunityRules.BookStatus(status);
                var query = sub.StringValue("szukaj");
                int page = sub.Get("strona") is null ? 1 : sub.IntInRange("strona", 1, 500);
                return await library.ReadAsync(owner, d =>
                {
                    var books = d.Books.Where(b => b.Owner == owner && (status.Length == 0 || b.Status == status) &&
                    (b.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || b.Author.Contains(query, StringComparison.OrdinalIgnoreCase))).OrderByDescending(b => b.Id).ToArray();
                    return $"📚 {books.Length} wpisów • strona {page}/{Math.Max(1, (books.Length + 9) / 10)}\n" + string.Join("\n", books.Skip((page - 1) * 10).Take(10).Select(BookLine));
                });
            case "usun":
                return (await library.ChangeAsync(owner, d => d.Books.RemoveAll(b => b.Id == sub.IntValue("id") && b.Owner == owner))) > 0 ? "Usunięto." : "Nie znaleziono.";
            case "szczegoly":
                {
                    var b = await library.GetAsync(owner, sub.IntValue("id"));
                    return b is null ? "Nie znaleziono." : BookLine(b) + (b.Status == "przeczytana" ? $"\nUkończono: {(b.Finished == DateTimeOffset.MinValue ? "brak daty" : b.Finished.ToString("yyyy-MM-dd"))}" : "") + (b.Note.Length > 0 ? $"\nNotatka: {b.Note}" : "");
                }
            case "cel":
                var goalYear = Year(sub);
                var goal = sub.IntInRange("ksiazki", 1, 5000);
                await store.ChangeAsync(d => d.ReadingGoals[CommunityRules.GoalKey(owner, goalYear)] = goal);
                return $"Cel {goalYear}: {goal} książek.";
            case "statystyki":
                int year = Year(sub);
                return await library.ReadAsync(owner, d =>
                {
                    var stat = CommunityRules.Stats(d, owner, year);
                    var own = d.Books.Where(b => b.Owner == owner).ToArray();
                    var rated = own.Where(b => b.Status == "przeczytana" && b.Finished.Year == year && b.Rating.HasValue).Select(b => b.Rating!.Value).ToArray();
                    var g = store.Read(core => core.ReadingGoals.GetValueOrDefault(CommunityRules.GoalKey(owner, year)));
                    return $"📚 {year}: {stat.Count} książek, {stat.Pages} stron.\nŚrednia ocena: {(rated.Length == 0 ? "—" : rated.Average().ToString("0.0"))}/10\nCzytam: {own.Count(b => b.Status == "czytana")}, planuję: {own.Count(b => b.Status == "planowana")}" + (g > 0 ? $"\nCel: {stat.Count}/{g} ({Math.Round(100.0 * stat.Count / g)}%)" : "");
                });
            case "strony":
            case "status":
            case "postep":
            case "ocena":
                return await library.ChangeAsync(owner, d =>
                {
                    int i = d.Books.FindIndex(b => b.Owner == owner && b.Id == sub.IntValue("id"));
                    if (i < 0)
                        return "Nie znaleziono.";
                    var b = d.Books[i];
                    if (sub.Name == "strony")
                    {
                        var pages = sub.IntInRange("strony", 1, 30000);
                        b = b with
                        {
                            Pages = pages,
                            Progress = b.Status == "przeczytana" ? pages : Math.Min(b.Progress, pages)
                        };
                    }
                    else if (sub.Name == "status")
                    {
                        var next = CommunityRules.BookStatus(sub.StringValue("status"));
                        if (next != "przeczytana" && sub.StringValue("data").Length > 0)
                            throw new ArgumentException("Datę podaj tylko dla ukończonej książki.");
                        b = b with
                        {
                            Status = next,
                            Progress = next == "przeczytana" ? b.Pages : next == "planowana" ? 0 : b.Progress,
                            Finished = next == "przeczytana" ? (b.Status == "przeczytana" && sub.StringValue("data").Length == 0 ? b.Finished : FinishedDate(sub.StringValue("data"))) : b.Finished
                        };
                    }
                    else if (sub.Name == "postep")
                    {
                        if (b.Pages == 0)
                            throw new ArgumentException("Brak liczby stron dla tego wydania. Zmień status zamiast postępu.");
                        var pages = sub.IntInRange("strony", 0, b.Pages);
                        b = b with
                        {
                            Progress = pages,
                            Status = pages == b.Pages ? "przeczytana" : "czytana",
                            Finished = pages == b.Pages && b.Status != "przeczytana" ? FinishedDate("") : b.Finished
                        };
                    }
                    else
                    {
                        var note = sub.Get("notatka") is null ? b.Note : sub.StringValue("notatka").Trim();
                        if (note.Length > 1000)
                            throw new ArgumentException("Notatka: maks. 1000 znaków.");
                        b = b with
                        {
                            Rating = sub.IntInRange("ocena", 1, 10),
                            Note = note
                        };
                    }
                    d.Books[i] = b;
                    return "Zapisano. " + BookLine(b);
                });
            default:
                return await library.ChangeAsync(owner, d =>
                {
                    if (d.Books.Count(b => b.Owner == owner) >= 5000)
                        throw new ArgumentException("Limit 5000 wpisów.");
                    var title = sub.RequiredText("tytul", 180);
                    var author = sub.RequiredText("autor", 120);
                    int pages = sub.Get("strony") is null ? 0 : sub.IntInRange("strony", 1, 30000);
                    var state = sub.StringValue("status").Length == 0 ? "przeczytana" : CommunityRules.BookStatus(sub.StringValue("status"));
                    if (state != "przeczytana" && sub.StringValue("data").Length > 0)
                        throw new ArgumentException("Datę podaj tylko dla ukończonej książki.");
                    int id = d.NextId++;
                    d.Books.Add(new Book(id, owner, title, author, pages, FinishedDate(sub.StringValue("data")), state, state == "przeczytana" ? pages : 0));
                    return $"Zapisano książkę #{id} ({state}).";
                });
        }
    }
}
