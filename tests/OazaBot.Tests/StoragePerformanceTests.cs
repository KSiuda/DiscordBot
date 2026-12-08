using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OazaBot.Infrastructure;
using Xunit;
using Xunit.Abstractions;
using OazaBot.Infrastructure.Persistence;

[Collection("PostgreSQL schema")]
public sealed class StoragePerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void SnapshotsAreDetachedIncludingNestedHistory()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "data.json");
        try
        {
            var store = new CommunityStore(path);
            var returned = store.Change(d => { d.Books.Add(new Book(d.NextId++, 1, "A", "B", 100, DateTimeOffset.UtcNow)); d.ClubHistory.Add(new ClubResult("Round", DateTimeOffset.UtcNow, [new Proposal(2, 1, "A", "B")], new() { { 2, 1 } })); return d; });
            returned.Books.Clear();
            returned.ClubHistory[0].Counts.Clear();
            var snapshot = store.Read(d => d);
            snapshot.ClubHistory[0].Proposals.Clear();
            snapshot.Books.Clear();
            Assert.Single(store.Read(d => d.Books));
            Assert.Single(store.Read(d => d.ClubHistory[0].Counts));
            Assert.Single(store.Read(d => d.ClubHistory[0].Proposals));
        }
        finally { if (Directory.Exists(Path.GetDirectoryName(path))) Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Fact]
    [Trait("Category", "PostgreSQL")]
    public async Task PostgresMigrationAndConcurrentVoteScenarios()
    {
        var connection = TestEnvironment.RequirePostgres();
        var guild = (ulong)Random.Shared.NextInt64(1, long.MaxValue - 1);
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "legacy.json");
        var channelPath = Path.Combine(dir, "channels.json");
        try
        {
            var legacy = new CommunityData { VotingOpen = true };
            // Entire community represented, with 25,000 book entries. All data is synthetic.
            for (ulong owner = 1; owner <= 2500; owner++)
                for (int i = 0; i < 10; i++)
                    legacy.Books.Add(new Book(legacy.NextId++, owner, "Book " + i, "Author", 300, DateTimeOffset.UtcNow));
            legacy.Proposals.Add(new Proposal(legacy.NextId++, 1, "First", "Author"));
            legacy.Proposals.Add(new Proposal(legacy.NextId++, 1, "Second", "Author"));
            CommunityRules.AddReminder(legacy, 1, 0, DateTimeOffset.UtcNow.AddDays(1), "Test");
            File.WriteAllText(path, JsonSerializer.Serialize(legacy));
            File.WriteAllText(channelPath, "[123,456]");
            Assert.Throws<InvalidOperationException>(() => new CommunityStore(path, new PostgresCommunityPersistence(connection, guild)));
            var migration = Stopwatch.StartNew();
            var store = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild), true, channelPath);
            output.WriteLine($"migration: 25,000 books, {migration.Elapsed.TotalMilliseconds:F0} ms");
            Assert.Equal(25000, store.Read(d => d.Books.Count));
            Assert.Single(store.Read(d => d.Reminders));
            Assert.True(store.Probe());
            var channels = new ChannelStore(channelPath, store);
            Assert.Equal(new ulong[] { 123, 456 }, channels.List());
            Assert.True(await channels.SetAsync(789, true));
            var stale = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild));
            var proposal = legacy.Proposals[0].Id;
            foreach (var size in new[] { 10, 50, 100, 250 })
            {
                var timings = new double[size];
                using var start = new ManualResetEventSlim(false);
                var workers = Enumerable.Range(0, size).Select(i => Task.Run(() =>
                {
                    start.Wait();
                    var sw = Stopwatch.StartNew();
                    Assert.True(store.Change(d => CommunityRules.Vote(d, (ulong)i + 1, proposal)));
                    timings[i] = sw.Elapsed.TotalMilliseconds;
                })).ToArray();
                var total = Stopwatch.StartNew();
                start.Set();
                await Task.WhenAll(workers);
                total.Stop();
                Array.Sort(timings);
                output.WriteLine($"votes={size}; total_ms={total.Elapsed.TotalMilliseconds:F0}; per_operation_p95_ms={timings[(int)Math.Ceiling(size * .95) - 1]:F1}; max_ms={timings[^1]:F1}");
                Assert.Equal(size, store.Read(d => d.Votes.Count));
                Assert.Equal(25000, store.Read(d => d.Books.Count));
            }
            Assert.Throws<DbUpdateConcurrencyException>(() => stale.Change(d => d.Votes.ClearAndReturn()));
            Assert.False(stale.Probe());
            var reopened = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild));
            Assert.Equal(new ulong[] { 123, 456, 789 }, new ChannelStore(channelPath, reopened).List());
            Assert.Equal(250, reopened.Read(d => d.Votes.Count));
            Assert.Equal(25000, reopened.Read(d => d.Books.Count));
            Assert.Equal(legacy.Books[0], reopened.Read(d => d.Books[0]));
            Assert.Single(reopened.Read(d => d.Reminders));
            var other = new CommunityStore(Path.Combine(dir, "empty.json"), new PostgresCommunityPersistence(connection, guild + 1));
            Assert.Empty(other.Read(d => d.Books));
            Assert.Empty(other.Read(d => d.Votes));
            Assert.True(File.Exists(path)); // Import does not remove source data.
        }
        finally
        {
            Directory.Delete(dir, true);
            await using var db = new Npgsql.NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var command = new Npgsql.NpgsqlCommand("DELETE FROM oazabot_items_v1 WHERE scope IN (@a,@b); DELETE FROM oazabot_state_v1 WHERE scope IN (@a,@b);", db);
            command.Parameters.AddWithValue("a", guild.ToString(System.Globalization.CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("b", (guild + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            await command.ExecuteNonQueryAsync();
        }
    }
}
file static class TestDictionaryExtensions
{
    public static bool ClearAndReturn<TKey, TValue>(this Dictionary<TKey, TValue> value) where TKey : notnull
    {
        value.Clear();
        return true;
    }
}
