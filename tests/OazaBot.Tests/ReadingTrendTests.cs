using OazaBot.Infrastructure;
using Xunit;
using Npgsql;
using System.Globalization;
using OazaBot.Infrastructure.Persistence;
using OazaBot.Features.ReadingTrends;

[Collection("PostgreSQL schema")]
public sealed class ReadingTrendTests
{
    private static readonly DateOnly Start = new(2026, 1, 1), End = new(2026, 11, 30);
    private static Book Finished(int id, ulong owner, string title, string author, int month = 1)
        => new(id, owner, title, author, 200, new DateTimeOffset(2026, month, 5, 12, 0, 0, TimeSpan.Zero));
    [Fact]
    public void ConsentIsIndependentAndWithdrawsWithStats()
    {
        var s = new SocialData();
        SocialRules.SetProfile(s, 1, new(ShareStats: true));
        Assert.False(ReadingTrendRules.Consented(SocialRules.Profile(s, 1)));
        SocialRules.SetProfile(s, 1, new(ShareStats: true, ShareReadingTrends: true));
        Assert.False(SocialRules.Profile(s, 1).ShareProfile);
        Assert.Empty(ReadingTrendRules.Owners(new(), s, _ => true));
        Assert.Equal(new ulong[] { 1 }, ReadingTrendRules.Owners(new(ReadingTrends: true), s, _ => true));
        Assert.Empty(ReadingTrendRules.Owners(new(ReadingTrends: true), s, _ => false));
        SocialRules.SetProfile(s, 1, SocialRules.Profile(s, 1) with
        {
            ShareStats = false
        });
        Assert.False(SocialRules.Profile(s, 1).ShareReadingTrends);
        Assert.Null(FeatureAccessService.SocialAction(["trendconsent", "0"]));
        Assert.Equal(Feature.CommunityStatistics, FeatureAccessService.SocialAction(["trends"]));
    }
    [Fact]
    public void EveryBucketNeedsFiveDistinctConsentingReaders()
    {
        var rows = Enumerable.Range(1, 5).Select(i => Finished(i, (ulong)i, " Popular ", "AUTHOR")).ToList();
        rows.AddRange(Enumerable.Range(10, 6).Select(i => Finished(i, 1, "Rare", "Other", 2)));
        rows.Add(Finished(20, 6, "Popular", "Author"));
        rows.Add(Finished(21, 2, "Popular", "Author", 12));
        rows.Add(Finished(22, 2, "Unfinished", "Author") with
        {
            Status = "czytana"
        });
        var owners = new HashSet<ulong> { 1, 2, 3, 4, 5 };
        var result = ReadingTrendRules.Build(rows, owners, Start, End);
        Assert.Equal(3, result.Length);
        Assert.Equal(new ReadingTrendBucket("book", "popular", "author", 5, 5), Assert.Single(result, x => x.Kind == "book"));
        Assert.Equal(new ReadingTrendBucket("month", "2026-01", null, 5, 5), Assert.Single(result, x => x.Kind == "month"));
        Assert.Equal(5, Assert.Single(result, x => x.Kind == "author").Readers);
        Assert.Empty(ReadingTrendRules.Build(rows, new() { 1, 2, 3, 4 }, Start, End));
    }
    [Fact]
    public void PeriodsExcludeCurrentPartialMonth()
    {
        Assert.Equal((Start, End), ReadingTrendRules.Period(new(2026, 12, 5), "year"));
        Assert.Equal((new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)), ReadingTrendRules.Period(new(2026, 12, 5), "lastyear"));
        Assert.Throws<ArgumentException>(() => ReadingTrendRules.ValidatePeriod(Start, new(2026, 12, 5)));
    }
    [Fact]
    [Trait("Category", "PostgreSQL")]
    public async Task PostgresReturnsOnlyThresholdedAggregateBuckets()
    {
        var connection = TestEnvironment.RequirePostgres();
        var guild = (ulong)Random.Shared.NextInt64(1, long.MaxValue - 1);
        var scope = guild.ToString(CultureInfo.InvariantCulture);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "absent.json");
        try
        {
            var store = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild, true));
            var repo = new LibraryRepository(store, new PostgresLibraryRepository(connection, guild));
            foreach (ulong owner in new ulong[] { 1, 2, 3, 4, 5, 6 })
                await repo.ChangeAsync(owner, d =>
                {
                    d.Books.Add(Finished(d.NextId++, owner, "Popular", "Author"));
                    if (owner == 1)
                        d.Books.Add(Finished(d.NextId++, owner, "Rare", "Other", 2));
                    return true;
                });
            var rows = await repo.TrendsAsync(new() { 1, 2, 3, 4, 5 }, Start, End);
            Assert.Equal(3, rows.Length);
            Assert.Equal(new ReadingTrendBucket("book", "popular", "author", 5, 5), Assert.Single(rows, x => x.Kind == "book"));
            Assert.Equal(new ReadingTrendBucket("month", "2026-01", null, 5, 5), Assert.Single(rows, x => x.Kind == "month"));
            Assert.Equal(new ReadingTrendBucket("author", "author", null, 5, 5), Assert.Single(rows, x => x.Kind == "author"));
        }
        finally
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var cmd = new NpgsqlCommand("DELETE FROM oazabot_library_v2 WHERE scope=@scope; DELETE FROM oazabot_library_owners_v2 WHERE scope=@scope; DELETE FROM oazabot_items_v1 WHERE scope=@scope; DELETE FROM oazabot_state_v1 WHERE scope=@scope;", db);
            cmd.Parameters.AddWithValue("scope", scope);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
