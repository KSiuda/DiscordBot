using System.Globalization;
using System.Text.Json;
namespace OazaBot.Infrastructure;

public sealed record LiteraryContest(string Id, string Title, DateOnly Deadline, string Category, string Summary, string Length, string Link, string DeadlineType, DateOnly? Start);
public sealed record ContestSnapshot(string Updated, IReadOnlyList<LiteraryContest> Entries);
public sealed class ContestCatalog(IHttpClientFactory factory)
{
    public const string Site = "https://ksiuda.github.io/konkursyliterackie/";
    public const string Feed = "https://raw.githubusercontent.com/KSiuda/konkursyliterackie/main/docs/data.json";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ContestSnapshot? _cache;
    private DateTimeOffset _until;
    public static ContestSnapshot Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var entries = new List<LiteraryContest>();
        var ids = new HashSet<string>();
        foreach (var e in root.GetProperty("entries").EnumerateArray().Take(2000))
        {
            string Get(string key) => CatalogJson.Text(e, key) ?? "";
            var id = Get("id");
            var title = Get("title");
            var link = Get("link");
            if (id.Length is < 1 or > 40 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') || !ids.Add(id) || title.Length == 0 || !DateOnly.TryParseExact(Get("deadline"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var deadline))
                continue;
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != "https" && uri.Scheme != "http" || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
                link = Site;
            DateOnly? start = DateOnly.TryParseExact(Get("startDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var startDate) ? startDate : null;
            entries.Add(new(id, BookIdentity.Clip(title, 180), deadline, CatalogJson.Authors(e, "categories"), BookIdentity.Clip(Get("summary"), 500), BookIdentity.Clip(Get("length"), 500), link, BookIdentity.Clip(Get("deadlineType"), 100), start));
        }
        return new(CatalogJson.Text(root, "updated") ?? "nieznana", entries.OrderBy(e => e.Deadline).ToArray());
    }
    public async Task<ContestSnapshot> GetAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_cache is not null && _until > DateTimeOffset.UtcNow)
                return _cache;
            using var response = await factory.CreateClient("book-catalog").GetAsync(Feed, ct);
            response.EnsureSuccessStatusCode();
            _cache = Parse(await response.Content.ReadAsStringAsync(ct));
            _until = DateTimeOffset.UtcNow.AddMinutes(15);
            return _cache;
        }
        finally { _gate.Release(); }
    }
}
