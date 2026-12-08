using Microsoft.Extensions.Logging.Abstractions;
using OazaBot.Infrastructure;
using Xunit;

public sealed class CatalogConcurrencyTests
{
    private sealed class Provider : IBookMetadataProvider
    {
        public string Name => "Fake";
        public int Calls;
        public async Task<IReadOnlyList<CatalogBook>> SearchAsync(string query, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(50, ct);
            return [new("fake", "1", query, "Author", 100, null, null, "https://example.com")];
        }
    }
    [Fact]
    public async Task ConcurrentIdenticalSearchesShareOneProviderRequest()
    {
        var provider = new Provider();
        var catalog = new BookCatalog([provider], NullLogger<BookCatalog>.Instance);
        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => catalog.SearchAsync("Same book")));
        Assert.Equal(1, provider.Calls);
        Assert.All(results, x => Assert.Single(x.Books));
        await catalog.SearchAsync(" SAME BOOK ");
        Assert.Equal(1, provider.Calls);
    }
    private sealed class LimitedProvider : IBookMetadataProvider
    {
        public string Name => "Limited"; public int Calls;
        public Task<IReadOnlyList<CatalogBook>> SearchAsync(string query, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            throw new CatalogRateLimitException(TimeSpan.FromMinutes(2));
        }
    }
    [Fact]
    public async Task RateLimitPreventsFurtherCallsForDifferentQueries()
    {
        var provider = new LimitedProvider();
        var catalog = new BookCatalog([provider], NullLogger<BookCatalog>.Instance);
        Assert.Single((await catalog.SearchAsync("First book")).Unavailable);
        Assert.Single((await catalog.SearchAsync("Second book")).Unavailable);
        Assert.Equal(1, provider.Calls);
    }
}
