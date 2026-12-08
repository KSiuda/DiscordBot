using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using OazaBot.Infrastructure;
namespace OazaBot.Features.Library.Import;

public sealed record ImportBatch(IReadOnlyList<Book> Books, int Skipped);
public static class GoodreadsCsv
{
    public const int MaxBytes = 4 * 1024 * 1024;
    public static ImportBatch Parse(Stream stream, ulong owner)
    {
        using var parser = new TextFieldParser(stream, Encoding.UTF8, true);
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        var header = parser.ReadFields() ?? throw new ArgumentException("Pusty CSV.");
        var columns = header.Select((x, i) => (Name: x.Trim().TrimStart('\uFEFF'), Index: i)).ToDictionary(x => x.Name, x => x.Index, StringComparer.OrdinalIgnoreCase);
        foreach (var required in new[] { "Book Id", "Title", "Author", "Exclusive Shelf" })
            if (!columns.ContainsKey(required))
                throw new ArgumentException("Wymagany oryginalny eksport Goodreads CSV.");
        var books = new List<Book>();
        int skipped = 0, rows = 0;
        while (!parser.EndOfData)
        {
            if (++rows > 5000)
                throw new ArgumentException("Limit 5000 wierszy na import.");
            var fields = parser.ReadFields() ?? [];
            string Get(string name) => columns.TryGetValue(name, out var i) && i < fields.Length ? fields[i].Trim() : "";
            var id = Get("Book Id");
            var title = Get("Title");
            var author = Get("Author");
            var status = Get("Exclusive Shelf").ToLowerInvariant() switch
            {
                "read" => "przeczytana",
                "currently-reading" => "czytana",
                "to-read" => "planowana",
                "dnf" => "porzucona",
                _ => ""
            };
            if (id.Length == 0 || id.Length > 30 || !id.All(char.IsAsciiDigit) || title.Length == 0 || author.Length == 0 || status.Length == 0)
            {
                skipped++;
                continue;
            }
            int.TryParse(Get("Number of Pages"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pages);
            pages = Math.Clamp(pages, 0, 30000);
            int.TryParse(Get("My Rating"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rating);
            int? original = rating is >= 1 and <= 5 ? rating : null;
            var date = DateTimeOffset.MinValue;
            if (DateOnly.TryParseExact(Get("Date Read"), new[] { "yyyy/MM/dd", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day <= DateOnly.FromDateTime(DateTime.UtcNow))
                date = new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
            var isbn = BookIdentity.Isbn(Get("ISBN13")) ?? BookIdentity.Isbn(Get("ISBN"));
            books.Add(new(0, owner, BookIdentity.Clip(title, 180), BookIdentity.Clip(author, 120), pages, date, status, status == "przeczytana" ? pages : 0, original * 2, "", isbn, null, "goodreads", id, "https://www.goodreads.com/book/show/" + id, original));
        }
        return new(books, skipped);
    }
    public static (int Added, int Duplicates, int Limit) Merge(CommunityData data, ulong owner, ImportBatch batch)
    {
        int added = 0, duplicates = 0, limit = 0;
        var own = data.Books.Where(x => x.Owner == owner).ToList();
        var external = new HashSet<(string, string)>();
        var isbns = new HashSet<string>();
        var titles = new HashSet<(string, string)>();
        var noIsbnTitles = new HashSet<(string, string)>();
        static (string, string) TitleKey(Book x) => (BookIdentity.Normalize(x.Title), BookIdentity.Normalize(x.Author));
        void Index(Book x)
        {
            if (!string.IsNullOrEmpty(x.Source) && !string.IsNullOrEmpty(x.ExternalId))
                external.Add((x.Source, x.ExternalId));
            var title = TitleKey(x);
            titles.Add(title);
            if (BookIdentity.Isbn(x.Isbn) is { } isbn)
                isbns.Add(isbn);
            else
                noIsbnTitles.Add(title);
        }
        foreach (var x in own)
            Index(x);
        foreach (var book in batch.Books)
        {
            if (book.Owner != owner)
                throw new ArgumentException("Nieprawidłowy właściciel importu.");
            var isbn = BookIdentity.Isbn(book.Isbn);
            var title = TitleKey(book);
            if ((!string.IsNullOrEmpty(book.Source) && !string.IsNullOrEmpty(book.ExternalId) && external.Contains((book.Source, book.ExternalId))) || (isbn is null ? titles.Contains(title) : isbns.Contains(isbn) || noIsbnTitles.Contains(title)))
            {
                duplicates++;
                continue;
            }
            if (own.Count >= 5000)
            {
                limit++;
                continue;
            }
            var entry = book with
            {
                Id = data.NextId++
            };
            data.Books.Add(entry);
            own.Add(entry);
            Index(entry);
            added++;
        }
        return (added, duplicates, limit);
    }
    public static byte[] Export(IEnumerable<Book> books)
    {
        // Prefix spreadsheet formula characters in untrusted fields.
        static string Cell(string? s)
        {
            s ??= "";
            if (s.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' || s.StartsWith('\t') || s.StartsWith('\r'))
                s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        var b = new StringBuilder("Title,Author,ISBN13,Pages,Status,Progress,Rating10,Date Read,Source,ExternalId,SourceUrl,Note\r\n");
        foreach (var x in books)
            b.AppendLine(string.Join(",", new[] { x.Title, x.Author, x.Isbn, x.Pages.ToString(CultureInfo.InvariantCulture), x.Status, x.Progress.ToString(CultureInfo.InvariantCulture), x.Rating?.ToString(CultureInfo.InvariantCulture), x.Status == "przeczytana" && x.Finished != DateTimeOffset.MinValue ? x.Finished.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "", x.Source, x.ExternalId, x.SourceUrl, x.Note }.Select(Cell)));
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(b.ToString())).ToArray();
    }
}
