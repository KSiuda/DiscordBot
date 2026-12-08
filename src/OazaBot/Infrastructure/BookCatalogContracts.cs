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
