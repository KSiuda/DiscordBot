using System.Globalization;
using System.Text.Json;
using OazaBot.Infrastructure;

namespace OazaBot.Infrastructure.ExternalServices.Books;

public sealed class OpenLibraryProvider(IHttpClientFactory factory) : IBookMetadataProvider
{
    public string Name => "Open Library";
    private readonly SemaphoreSlim _rateGate = new(1);
    private DateTimeOffset _last = DateTimeOffset.MinValue;
    private async Task<HttpResponseMessage> GetAsync(string url, CancellationToken ct)
    {
        await _rateGate.WaitAsync(ct);
        try
        {
            var delay = _last.AddSeconds(1) - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, ct);
            _last = DateTimeOffset.UtcNow;
            return await factory.CreateClient("book-catalog").GetAsync(url, ct);
        }
        finally { _rateGate.Release(); }
    }
    public async Task<IReadOnlyList<CatalogBook>> SearchAsync(string query, CancellationToken ct)
    {
        using var response = await GetAsync("https://openlibrary.org/search.json?limit=8&lang=pl&fields=key,title,author_name,cover_i,first_publish_year&q=" + Uri.EscapeDataString(query), ct);
        CatalogJson.EnsureSuccess(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var result = new List<CatalogBook>();
        foreach (var item in CatalogJson.Array(json.RootElement, "docs"))
        {
            var id = CatalogJson.Text(item, "key");
            if (id is not null && id.StartsWith("OL", StringComparison.Ordinal))
                id = "/works/" + id;
            var title = CatalogJson.Text(item, "title");
            var author = CatalogJson.Authors(item, "author_name");
            if (id is null || !id.StartsWith("/works/OL", StringComparison.Ordinal) || !id[7..].All(char.IsAsciiLetterOrDigit) || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(author))
                continue;
            var cover = CatalogJson.Number(item, "cover_i");
            var year = CatalogJson.Number(item, "first_publish_year");
            // Work-level records must not pretend to describe a specific edition.
            result.Add(new("openlibrary", id, BookIdentity.Clip(title, 180), BookIdentity.Clip(author, 120), 0, null, cover > 0 ? $"https://covers.openlibrary.org/b/id/{cover}-M.jpg" : null, "https://openlibrary.org" + id, Year: year > 0 ? year.ToString(CultureInfo.InvariantCulture) : null));
        }
        return result;
    }

    public async Task<IReadOnlyList<CatalogBook>> EditionsAsync(CatalogBook work, CancellationToken ct)
    {
        if (work.Source != "openlibrary" || !System.Text.RegularExpressions.Regex.IsMatch(work.ExternalId, @"^/works/OL[0-9]+W$"))
            throw new ArgumentException("Wybierz dzieło Open Library.");
        using var response = await GetAsync("https://openlibrary.org" + work.ExternalId + "/editions.json?limit=25", ct);
        CatalogJson.EnsureSuccess(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var editions = new List<CatalogBook>();
        foreach (var item in CatalogJson.Array(json.RootElement, "entries"))
        {
            var id = CatalogJson.Text(item, "key");
            var title = CatalogJson.Text(item, "title");
            if (id is null || !System.Text.RegularExpressions.Regex.IsMatch(id, @"^/books/OL[0-9]+M$") || string.IsNullOrWhiteSpace(title))
                continue;
            var isbn = CatalogJson.Array(item, "isbn_13").Concat(CatalogJson.Array(item, "isbn_10")).Where(v => v.ValueKind == JsonValueKind.String).Select(v => BookIdentity.Isbn(v.GetString())).FirstOrDefault(v => v is not null);
            var cover = CatalogJson.Array(item, "covers").Where(v => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n > 0).Select(v => v.GetInt32()).FirstOrDefault();
            var lang = CatalogJson.Array(item, "languages").Select(v => CatalogJson.Text(v, "key")).FirstOrDefault(v => v is not null)?.Split('/').LastOrDefault();
            var publisher = CatalogJson.Authors(item, "publishers");
            editions.Add(new("openlibrary-edition", id, BookIdentity.Clip(title, 180), work.Author, Math.Clamp(CatalogJson.Number(item, "number_of_pages"), 0, 30000), isbn, cover > 0 ? $"https://covers.openlibrary.org/b/id/{cover}-M.jpg" : null, "https://openlibrary.org" + id, lang, string.IsNullOrWhiteSpace(publisher) ? null : publisher, CatalogJson.Text(item, "publish_date")));
        }
        return editions.OrderByDescending(x => x.Language == "pol").ThenByDescending(x => x.Pages > 0).ToArray();
    }
}
