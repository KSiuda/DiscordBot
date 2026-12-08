using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Npgsql;
using OazaBot.Infrastructure;
using Xunit;
using Xunit.Abstractions;
using OazaBot.Infrastructure.Persistence;

[Collection("PostgreSQL schema")]
public sealed class StorageSoakTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Soak")]
    public async Task PacedSyntheticStorageSoak()
    {
        var seconds = TestEnvironment.RequireSoakDuration();
        var connection = TestEnvironment.RequirePostgres();
        var guild = (ulong)Random.Shared.NextInt64(1, long.MaxValue - 1);
        var scope = guild.ToString(CultureInfo.InvariantCulture);
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new CommunityStore(Path.Combine(dir, "absent.json"), new PostgresCommunityPersistence(connection, guild, true));
            var repo = new PostgresLibraryRepository(connection, guild);
            var proposal = await store.ChangeAsync(d => { int id = d.NextId++; d.Proposals.Add(new Proposal(id, 1, "Synthetic", "Author")); d.VotingOpen = true; return id; });
            for (ulong owner = 1; owner <= 100; owner++)
                await repo.ChangeAsync(owner, d => { for (int j = 0; j < 20; j++) d.Books.Add(new Book(d.NextId++, owner, "Book " + j, "Author", 300, DateTimeOffset.UtcNow, "czytana")); return true; });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            var samples = new ConcurrentQueue<double>();
            long count = 0;
            var tasks = Enumerable.Range(0, 32).Select(async worker =>
            {
                int step = 0;
                while (!timeout.IsCancellationRequested)
                {
                    ulong owner = (ulong)((worker + step * 32) % 100 + 1);
                    var start = Stopwatch.GetTimestamp();
                    switch (step % 3)
                    {
                        case 0:
                            Assert.Equal(20, await repo.ReadAsync(owner, d => d.Books.Count));
                            break;
                        case 1:
                            Assert.True(await repo.ChangeAsync(owner, d => { d.Books[0] = d.Books[0] with { Progress = step % 300 }; return true; }));
                            break;
                        case 2:
                            Assert.True(await store.ChangeAsync(d => CommunityRules.Vote(d, owner, proposal)));
                            break;
                    }
                    samples.Enqueue(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    while (samples.Count > 4096)
                        samples.TryDequeue(out _);
                    Interlocked.Increment(ref count);
                    step++;
                    try
                    {
                        await Task.Delay(500 + Random.Shared.Next(1000), timeout.Token);
                    }
                    catch (OperationCanceledException) when (timeout.IsCancellationRequested) { break; }
                }
            }).ToArray();
            await Task.WhenAll(tasks);
            var sorted = samples.Order().ToArray();
            Assert.True(count > 0);
            Assert.True(await store.ProbeAsync());
            for (ulong owner = 1; owner <= 100; owner++)
                Assert.Equal(20, await repo.ReadAsync(owner, d => d.Books.Count));
            output.WriteLine($"soak_seconds={seconds}; operations={count}; recent_p95_ms={sorted[(int)Math.Ceiling(sorted.Length * .95) - 1]:F1}; managed_bytes={GC.GetTotalMemory(false)}; errors=0");
        }
        finally
        {
            Directory.Delete(dir, true);
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var cmd = new NpgsqlCommand("DELETE FROM oazabot_library_v2 WHERE scope=@scope; DELETE FROM oazabot_library_owners_v2 WHERE scope=@scope; DELETE FROM oazabot_items_v1 WHERE scope=@scope; DELETE FROM oazabot_state_v1 WHERE scope=@scope;", db);
            cmd.Parameters.AddWithValue("scope", scope);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
