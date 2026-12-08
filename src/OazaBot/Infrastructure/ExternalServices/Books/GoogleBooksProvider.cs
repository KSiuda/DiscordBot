using System.Text.Json;
using OazaBot.Infrastructure;

namespace OazaBot.Infrastructure.ExternalServices.Books;

public sealed class GoogleBooksProvider(IHttpClientFactory factory, IConfiguration config) : IBookMetadataProvider
{
    public string Name => "Google Books";
    public async Task<IReadOnlyList<CatalogBook>> SearchAsync(string query, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/books/v1/volumes?maxResults=8&printType=books&q=" + Uri.EscapeDataString(query));
        var key = config["Books:GoogleApiKey"];
        if (!string.IsNullOrWhiteSpace(key))
            request.Headers.TryAddWithoutValidation("X-Goog-Api-Key", key);
        using var response = await factory.CreateClient("book-catalog").SendAsync(request, ct);
        CatalogJson.EnsureSuccess(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var result = new List<CatalogBook>();
        foreach (var item in CatalogJson.Array(json.RootElement, "items"))
        {
            if (!item.TryGetProperty("volumeInfo", out var v))
                continue;
            var id = CatalogJson.Text(item, "id");
            var title = CatalogJson.Text(v, "title");
            var author = CatalogJson.Authors(v, "authors");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(author))
                continue;
            var isbn = CatalogJson.Array(v, "industryIdentifiers").Select(x => BookIdentity.Isbn(CatalogJson.Text(x, "identifier"))).FirstOrDefault(x => x is not null);
            var cover = v.TryGetProperty("imageLinks", out var images) ? CatalogJson.SafeCover(CatalogJson.Text(images, "thumbnail") ?? CatalogJson.Text(images, "smallThumbnail")) : null;
            result.Add(new("google", id, BookIdentity.Clip(title, 180), BookIdentity.Clip(author, 120), Math.Clamp(CatalogJson.Number(v, "pageCount"), 0, 30000), isbn, cover, "https://books.google.com/books?id=" + Uri.EscapeDataString(id), CatalogJson.Text(v, "language"), CatalogJson.Text(v, "publisher"), CatalogJson.Text(v, "publishedDate")));
        }
        return result;
    }
}
