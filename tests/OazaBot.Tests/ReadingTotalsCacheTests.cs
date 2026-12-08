using OazaBot.Features.Library;
using OazaBot.Infrastructure;
using Xunit;

public sealed class ReadingTotalsCacheTests
{
    private static readonly DateOnly JanuaryStart = new(2026, 1, 1);
    private static readonly DateOnly JanuaryEnd = new(2026, 1, 31);
    private static readonly DateTimeOffset Finished = new(2026, 1, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CachedTotalsAreScopedToOwnerSetAndPeriod()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            var library = new LibraryRepository(store);
            var cache = new ReadingTotalsCache(library);
            await library.ChangeAsync(7, d =>
            {
                d.Books.Add(new(d.NextId++, 7, "First", "Author", 200, Finished));
                return true;
            });
            await library.ChangeAsync(8, d =>
            {
                d.Books.Add(new(d.NextId++, 8, "Second", "Author", 300, Finished));
                return true;
            });

            Assert.Equal(new ReadingTotals(1, 1, 200), await cache.GetAsync([7], JanuaryStart, JanuaryEnd));
            Assert.Equal(new ReadingTotals(1, 1, 300), await cache.GetAsync([8], JanuaryStart, JanuaryEnd));
            Assert.Equal(new ReadingTotals(2, 2, 500), await cache.GetAsync([7, 8], JanuaryStart, JanuaryEnd));
            Assert.Equal(new ReadingTotals(2, 2, 500), await cache.GetAsync([8, 7], JanuaryStart, JanuaryEnd));
            Assert.Equal(new ReadingTotals(0, 0, 0), await cache.GetAsync([7, 8], new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task InvalidationRefreshesPreviouslyCachedTotalsAfterErasure()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            var library = new LibraryRepository(store);
            var cache = new ReadingTotalsCache(library);
            await library.ChangeAsync(7, d =>
            {
                d.Books.Add(new(d.NextId++, 7, "First", "Author", 200, Finished));
                return true;
            });

            Assert.Equal(new ReadingTotals(1, 1, 200), await cache.GetAsync([7], JanuaryStart, JanuaryEnd));
            await library.ChangeAsync(7, d => d.Books.RemoveAll(b => b.Owner == 7));
            cache.Invalidate();

            Assert.Equal(new ReadingTotals(0, 0, 0), await cache.GetAsync([7], JanuaryStart, JanuaryEnd));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
