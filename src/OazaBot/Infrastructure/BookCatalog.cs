using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace OazaBot.Infrastructure;

public sealed record CatalogBook(string Source, string ExternalId, string Title, string Author, int Pages, string? Isbn, string? CoverUrl, string SourceUrl, string? Language = null, string? Publisher = null, string? Year = null);
public sealed record CatalogSearch(IReadOnlyList<CatalogBook> Books, IReadOnlyList<string> Unavailable);
public sealed class CatalogRateLimitException(TimeSpan delay) : HttpRequestException("Catalog provider rate limited", null, System.Net.HttpStatusCode.TooManyRequests)
{
    public TimeSpan Delay { get; } = delay;
}

public interface IBookMetadataProvider
{
    string Name
    {
        get;
    }
    Task<IReadOnlyList<CatalogBook>> SearchAsync(string query, CancellationToken ct);
}

public static class BookIdentity
{
    public static string? Isbn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var s = new string(value.Where(c => char.IsAsciiDigit(c) || c is 'X' or 'x').ToArray()).ToUpperInvariant();
        if (s.Length == 10 && s[..9].All(char.IsAsciiDigit) && (char.IsAsciiDigit(s[9]) || s[9] == 'X'))
        {
            if (s.Select((c, i) => (c == 'X' ? 10 : c - '0') * (10 - i)).Sum() % 11 != 0)
                return null;
            var prefix = "978" + s[..9];
            return prefix + ((10 - prefix.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10) % 10);
        }
        if (s.Length == 13 && s.All(char.IsAsciiDigit) && s.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10 == 0)
            return s;
        return null;
    }
    public static string Normalize(string s) => string.Join(" ", s.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    public static bool Same(Book a, Book b)
    {
        if (a.Source == b.Source && !string.IsNullOrEmpty(a.Source) && !string.IsNullOrEmpty(a.ExternalId) && a.ExternalId == b.ExternalId)
            return true;
        var ai = Isbn(a.Isbn);
        var bi = Isbn(b.Isbn);
        if (ai is not null && bi is not null)
            return ai == bi;
        return Normalize(a.Title) == Normalize(b.Title) && Normalize(a.Author) == Normalize(b.Author);
    }
    public static string Clip(string s, int max) => s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];
}
public sealed class BookCatalog(IEnumerable<IBookMetadataProvider> providers, ILogger<BookCatalog> logger)
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 200 });
    private readonly SemaphoreSlim _slots = new(4);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<CatalogSearch>>> _inflight = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ProviderHealth> _health = new();
    private sealed class ProviderHealth
    {
        public int Failures; public long RetryAt;
    }
    public async Task<IReadOnlyList<CatalogBook>> EditionsAsync(CatalogBook work, CancellationToken ct = default)
    {
        var provider = providers.OfType<OpenLibraryProvider>().SingleOrDefault();
        if (provider is null)
            return [];
        var key = "editions:" + work.ExternalId;
        if (_cache.TryGetValue<IReadOnlyList<CatalogBook>>(key, out var cached) && cached is not null)
            return cached;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        if (!await _slots.WaitAsync(TimeSpan.FromSeconds(4), deadline.Token))
            throw new ArgumentException("Katalog jest zajęty. Spróbuj ponownie za chwilę.");
        try
        {
            var editions = await InvokeProviderAsync(provider.Name, t => provider.EditionsAsync(work, t), deadline.Token);
            _cache.Set(key, editions, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10) });
            return editions;
        }
        finally { _slots.Release(); }
    }
    public async Task<CatalogSearch> SearchAsync(string query, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length is < 2 or > 180)
            throw new ArgumentException("Wpisz od 2 do 180 znaków.");
        var key = BookIdentity.Normalize(query);
        if (_cache.TryGetValue<CatalogSearch>(key, out var cached) && cached is not null)
            return cached;
        var task = _inflight.GetOrAdd(key, _ => new Lazy<Task<CatalogSearch>>(() => SearchCoreAsync(key, query), LazyThreadSafetyMode.ExecutionAndPublication));
        return await task.Value.WaitAsync(ct);
    }
    private async Task<CatalogSearch> SearchCoreAsync(string key, string query)
    {
        try
        {
            if (!await _slots.WaitAsync(TimeSpan.FromSeconds(4)))
                throw new ArgumentException("Katalog jest zajęty. Spróbuj ponownie za chwilę.");
            try
            {
                if (_cache.TryGetValue<CatalogSearch>(key, out var cached) && cached is not null)
                    return cached;
                var all = await Task.WhenAll(providers.Select(p => SearchProviderAsync(p, query)));
                var result = new CatalogSearch(all.SelectMany(x => x.Books.Take(8)).DistinctBy(x => (x.Source, x.ExternalId)).Take(16).ToArray(), all.Where(x => x.Failed).Select(x => x.Name).ToArray());
                _cache.Set(key, result, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = result.Unavailable.Count == 0 ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(20) });
                return result;
            }
            finally { _slots.Release(); }
        }
        finally { _inflight.TryRemove(key, out _); }
    }
    private async Task<(string Name, IReadOnlyList<CatalogBook> Books, bool Failed)> SearchProviderAsync(IBookMetadataProvider provider, string query)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try
        {
            return (provider.Name, await InvokeProviderAsync(provider.Name, t => provider.SearchAsync(query, t), timeout.Token), false);
        }
        catch (Exception ex) { logger.LogWarning("Catalog provider {Provider} failed: {Type}", provider.Name, ex.GetType().Name); return (provider.Name, [], true); }
    }
    private async Task<T> InvokeProviderAsync<T>(string name, Func<CancellationToken, Task<T>> invoke, CancellationToken ct)
    {
        var health = _health.GetOrAdd(name, _ => new());
        if (Environment.TickCount64 < Interlocked.Read(ref health.RetryAt))
            throw new ArgumentException("Katalog chwilowo niedostępny.");
        try
        {
            T result;
            try
            {
                result = await invoke(ct);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadGateway or System.Net.HttpStatusCode.ServiceUnavailable or System.Net.HttpStatusCode.GatewayTimeout)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 + Random.Shared.Next(250)), ct);
                result = await invoke(ct);
            }
            Interlocked.Exchange(ref health.Failures, 0);
            return result;
        }
        catch (Exception ex)
        {
            var failures = Interlocked.Increment(ref health.Failures);
            var delay = ex is CatalogRateLimitException limited ? limited.Delay : TimeSpan.FromSeconds(60);
            if (failures >= 3 || ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests })
            {
                long until = Environment.TickCount64 + (long)Math.Max(1000, delay.TotalMilliseconds);
                long existing;
                do
                {
                    existing = Interlocked.Read(ref health.RetryAt);
                    if (existing >= until)
                        break;
                } while (Interlocked.CompareExchange(ref health.RetryAt, until, existing) != existing);
            }
            throw;
        }
    }

}
public static class CatalogJson
{
    public static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            var retry = response.Headers.RetryAfter;
            var delay = retry?.Delta ?? (retry?.Date is { } date ? date - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(60));
            throw new CatalogRateLimitException(delay);
        }
        response.EnsureSuccessStatusCode();
    }
    public static string? Text(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    public static int Number(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : 0;
    public static JsonElement[] Array(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToArray() : [];
    public static string Authors(JsonElement e, string key) => string.Join(", ", Array(e, key).Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
    public static string? SafeCover(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
            return null;
        if (uri.Host is not ("books.google.com" or "books.googleusercontent.com" or "covers.openlibrary.org"))
            return null;
        return new UriBuilder(uri) { Scheme = "https", Port = -1 }.Uri.AbsoluteUri;
    }
}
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
