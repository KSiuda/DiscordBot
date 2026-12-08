using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Npgsql;
using OazaBot.Infrastructure;
using Xunit;
using Xunit.Abstractions;
using OazaBot.Infrastructure.Persistence;
using OazaBot.Features.Library.Import;

[Collection("PostgreSQL schema")]
public sealed class LibraryScaleTests(ITestOutputHelper output)
{
    [Theory]
    [Trait("Category", "PostgreSQL")]
    [InlineData(100)]
    [InlineData(300)]
    public async Task UpgradeAndMixedWorkloadFor2500Readers(int booksPerUser)
    {
        var connection = TestEnvironment.RequirePostgres();
        var guild = (ulong)Random.Shared.NextInt64(1, long.MaxValue - 2);
        var scope = guild.ToString(CultureInfo.InvariantCulture);
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "legacy.json");
        try
        {
            var legacy = new CommunityData { VotingOpen = true };
            legacy.Books.Add(new Book(legacy.NextId++, 1, "Original", "Author", 200, DateTimeOffset.UtcNow));
            legacy.Proposals.Add(new Proposal(legacy.NextId++, 1, "Choice", "Author"));
            File.WriteAllText(path, JsonSerializer.Serialize(legacy));
            var previous = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild), true);
            var store = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild, true));
            var repo = new LibraryRepository(store, new PostgresLibraryRepository(connection, guild));
            Assert.Empty(store.Read(d => d.Books));
            Assert.Equal("Original", await repo.ReadAsync(1, d => d.Books.Single().Title));
            Assert.False(previous.Probe());
            Assert.Throws<InvalidDataException>(() => new CommunityStore(path, new PostgresCommunityPersistence(connection, guild)));
            await using (var db = new NpgsqlConnection(connection))
            {
                await db.OpenAsync();
                // Populate actual library rows without timing data generation as a user operation.
                await using var seed = new NpgsqlCommand("""
                  INSERT INTO oazabot_library_owners_v2(scope,owner,next_id)
                    SELECT @scope,u::text,@books+1 FROM generate_series(1,2500) u
                    ON CONFLICT(scope,owner) DO UPDATE SET next_id=EXCLUDED.next_id;
                  INSERT INTO oazabot_library_v2(scope,owner,id,payload)
                    SELECT @scope,u::text,b,jsonb_build_object('Id',b,'Owner',u,'Title','Book '||b,'Author','Author','Pages',300,'Finished','2026-01-01T12:00:00+00:00','Status','czytana','Progress',20,'Note','')::text
                    FROM generate_series(1,2500) u CROSS JOIN generate_series(1,@books) b
                    ON CONFLICT(scope,owner,id) DO NOTHING;
                  """, db) { CommandTimeout = 120 };
                seed.Parameters.AddWithValue("scope", scope);
                seed.Parameters.AddWithValue("books", booksPerUser);
                await seed.ExecuteNonQueryAsync();
            }
            Assert.Equal(booksPerUser, await repo.ReadAsync(1, d => d.Books.Count));
            Assert.Equal(booksPerUser, await repo.ReadAsync(2500, d => d.Books.Count));
            Assert.Empty(await repo.ReadAsync(3000, d => d.Books));
            foreach (var size in new[] { 10, 50, 100, 250 })
            {
                using var limit = new SemaphoreSlim(24);
                var sw = Stopwatch.StartNew();
                var timings = await Task.WhenAll(Enumerable.Range(1, size).Select(async i =>
                {
                    var start = Stopwatch.GetTimestamp();
                    await limit.WaitAsync();
                    try
                    {
                        ulong owner = (ulong)i;
                        switch (i % 5)
                        {
                            case 0:
                                Assert.Equal(booksPerUser, await repo.ReadAsync(owner, d => d.Books.Count));
                                break;
                            case 1:
                                await repo.ChangeAsync(owner, d => { d.Books[0] = d.Books[0] with { Progress = 40 }; return true; });
                                break;
                            case 2:
                                Assert.True(await store.ChangeAsync(d => CommunityRules.Vote(d, owner, legacy.Proposals[0].Id)));
                                break;
                            case 3:
                                var batch = new ImportBatch(new[] { new Book(0, owner, "Book 2", "Author", 300, DateTimeOffset.UtcNow) }.Concat(Enumerable.Range(1, 10).Select(n => new Book(0, owner, "Imported " + n, "Author", 100, DateTimeOffset.UtcNow))).ToArray(), 0);
                                var preview = await repo.ReadAsync(owner, d => GoodreadsCsv.Merge(d, owner, batch));
                                var imported = await repo.ChangeAsync(owner, d => GoodreadsCsv.Merge(d, owner, batch));
                                Assert.Equal(preview, imported);
                                Assert.Equal(11, imported.Added + imported.Duplicates);
                                break;
                            case 4:
                                await store.ChangeAsync(d => CommunityRules.AddReminder(d, owner, 0, DateTimeOffset.UtcNow.AddDays(1), "Synthetic reminder"));
                                break;
                        }
                        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    }
                    finally { limit.Release(); }
                }));
                Array.Sort(timings);
                output.WriteLine($"books={2500 * booksPerUser}; mixed={size}; total_ms={sw.Elapsed.TotalMilliseconds:F0}; queued_p95_ms={timings[(int)Math.Ceiling(size * .95) - 1]:F1}; max_ms={timings[^1]:F1}");
            }
            var ids = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => repo.ChangeAsync(1, d => { int id = d.NextId++; d.Books.Add(new Book(id, 1, "New " + i, "Author", 100, DateTimeOffset.UtcNow)); return id; })));
            Assert.Equal(20, ids.Distinct().Count());
            var last = ids.Max();
            await repo.ChangeAsync(1, d => d.Books.RemoveAll(b => b.Id == last));
            var newId = await repo.ChangeAsync(1, d => { int id = d.NextId++; d.Books.Add(new Book(id, 1, "Later", "Author", 100, DateTimeOffset.UtcNow)); return id; });
            Assert.True(newId > last);
            Assert.Equal(booksPerUser + 20, await repo.ReadAsync(1, d => d.Books.Count));
            Assert.Equal(booksPerUser, await repo.ReadAsync(2, d => d.Books.Count));
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.ChangeAsync(1, d => { d.Books.Add(new Book(d.NextId++, 2, "Wrong owner", "A", 10, DateTimeOffset.UtcNow)); return true; }));
            var otherStore = new CommunityStore(Path.Combine(dir, "empty.json"), new PostgresCommunityPersistence(connection, guild + 1, true));
            var other = new LibraryRepository(otherStore, new PostgresLibraryRepository(connection, guild + 1));
            Assert.Empty(await other.ReadAsync(1, d => d.Books));
            Assert.Equal(booksPerUser + 20, await new PostgresLibraryRepository(connection, guild).ReadAsync(1, d => d.Books.Count));
            Assert.True(store.Probe());
        }
        finally
        {
            Directory.Delete(dir, true);
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var cleanup = new NpgsqlCommand("DELETE FROM oazabot_library_v2 WHERE scope IN (@a,@b); DELETE FROM oazabot_library_owners_v2 WHERE scope IN (@a,@b); DELETE FROM oazabot_items_v1 WHERE scope IN (@a,@b); DELETE FROM oazabot_state_v1 WHERE scope IN (@a,@b);", db) { CommandTimeout = 120 };
            cleanup.Parameters.AddWithValue("a", scope);
            cleanup.Parameters.AddWithValue("b", (guild + 1).ToString(CultureInfo.InvariantCulture));
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}
