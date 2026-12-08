using System.Globalization;
using System.Text.Json;
using Npgsql;
using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Hosting;
using OazaBot.Infrastructure.Persistence;

[Collection("PostgreSQL schema")]
public sealed class ProductionFoundationTests
{
    [Fact]
    public void GuildAllowlistAndDmRoutingAreExplicit()
    {
        Assert.Equal(new ulong[] { 10, 20, 30 }, GuildRuntimeRegistry.ParseGuilds(20, "10, 30,20"));
        Assert.Throws<InvalidOperationException>(() => GuildRuntimeRegistry.ParseGuilds(20, "bad"));
        Assert.Throws<InvalidOperationException>(() => GuildRuntimeRegistry.ParseGuilds(20, "0"));
        Assert.Equal(20UL, GuildRuntimeRegistry.DmGuild("remdm:7:done", 20));
        Assert.Equal(30UL, GuildRuntimeRegistry.DmGuild("remdm:30:7:done", 20));
        Assert.Equal(10UL, GuildRuntimeRegistry.DmGuild("clubdm:10:round:0", 20));
        Assert.Null(GuildRuntimeRegistry.DmGuild("remdm:bad:7:done", 20));
        Assert.Null(GuildRuntimeRegistry.DmGuild("panel:20:nav:home", 20));
    }
    [Fact]
    [Trait("Category", "PostgreSQL")]
    public async Task BackupRoundTripPreservesScopeChannelsAndBookCounters()
    {
        var connection = TestEnvironment.RequirePostgres();
        var guild = (ulong)Random.Shared.NextInt64(1, long.MaxValue - 1);
        var scope = guild.ToString(CultureInfo.InvariantCulture);
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "absent.json");
        async Task Clean()
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var cmd = new NpgsqlCommand("DELETE FROM oazabot_library_v2 WHERE scope=@scope; DELETE FROM oazabot_library_owners_v2 WHERE scope=@scope; DELETE FROM oazabot_items_v1 WHERE scope=@scope; DELETE FROM oazabot_state_v1 WHERE scope=@scope;", db);
            cmd.Parameters.AddWithValue("scope", scope);
            await cmd.ExecuteNonQueryAsync();
        }
        try
        {
            var persistence = new PostgresCommunityPersistence(connection, guild, true);
            var store = new CommunityStore(path, persistence);
            var library = new PostgresLibraryRepository(connection, guild);
            var channels = new ChannelStore(path, store);
            await channels.SetAsync(123, true);
            store.Change(d => { d.Threads[123] = new ThreadSettings("Custom", 60, "hello"); CommunityRules.AddReminder(d, 17, 0, DateTimeOffset.UtcNow.AddDays(1), "hello"); d.ReadingGoals["17:2026"] = 50; return true; });
            var first = await library.ChangeAsync(17, d => { var id = d.NextId++; d.Books.Add(new Book(id, 17, "One", "Author", 200, DateTimeOffset.UtcNow)); return id; });
            var deleted = await library.ChangeAsync(17, d => { var id = d.NextId++; d.Books.Add(new Book(id, 17, "Deleted", "Author", 100, DateTimeOffset.UtcNow)); return id; });
            await library.ChangeAsync(17, d => d.Books.RemoveAll(b => b.Id == deleted));
            await store.ChangeSocialAsync(d => { SocialRules.SetProfile(d.Social, 17, new(true, true, true, "bio")); var board = SocialRules.CreateBoard(d, "Bingo", string.Join("\n", Enumerable.Range(1, 9).Select(i => "Category " + i)), new(2026, 1, 1), new(2026, 12, 31)); d.Social.BingoEntries.Add(new(board, 17, 0, first, "One", "Author", null)); return true; });
            await store.ChangeAsync(d =>
            {
                d.Integrations.Club = new(MeetingPoll: true, MonthlyCard: true, ProposalLimit: 1, WinnerCooldown: true, NativeVoiceEvent: true);
                d.Integrations.Set(IntegrationSlot.BuddyRead, 456);
                d.Integrations.Set(IntegrationSlot.ClubCurrentBook, 457);
                ConnectedContentRules.Link(d.Integrations, new(IntegrationSlot.BuddyRead, guild, 456, 789, ConnectedBook.Create("One", "Author")), guild);
                ConnectedContentRules.CompareExchangeCard(d.Integrations, guild, null, new(IntegrationSlot.ClubCurrentBook, guild, 457, 790, "current"));
                return true;
            });
            var backup = await store.ExportAsync(guild, channels);
            // Exercise the real on-disk JSON format used by the backup worker.
            var file = Path.Combine(dir, "backup.json");
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(backup));
            var decoded = JsonSerializer.Deserialize<CommunityBackup>(await File.ReadAllTextAsync(file))!;
            Assert.Equal(guild, decoded.GuildId);
            Assert.Single(decoded.Community.Books);
            Assert.Equal(first, decoded.Community.Books[0].Id);
            Assert.Equal(new ulong[] { 123 }, decoded.Channels);
            Assert.True(decoded.LibraryNextIds![17] > deleted);
            Assert.Throws<InvalidOperationException>(() => persistence.Restore(decoded));
            Assert.Throws<InvalidDataException>(() => new PostgresCommunityPersistence(connection, guild + 1, true).Restore(decoded));
            await Clean();
            new PostgresCommunityPersistence(connection, guild, true).Restore(decoded);
            var restored = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild, true));
            var restoredLib = new PostgresLibraryRepository(connection, guild);
            Assert.Equal("One", await restoredLib.ReadAsync(17, d => d.Books.Single().Title));
            Assert.True(restored.ReadProfile(17).ShareStats);
            Assert.Single(restored.Read(d => d.Social.BingoEntries, includeSocial: true));
            Assert.Single(restored.Read(d => d.Reminders));
            Assert.Equal(50, restored.Read(d => d.ReadingGoals["17:2026"]));
            Assert.Equal("Custom", restored.Read(d => d.Threads[123].Template));
            Assert.Equal(new ClubOptions(MeetingPoll: true, MonthlyCard: true, ProposalLimit: 1, WinnerCooldown: true, NativeVoiceEvent: true), restored.ReadIntegrations().Club);
            Assert.Equal(789UL, Assert.Single(restored.ReadIntegrations().BookPosts.Values).ThreadId);
            Assert.Equal(790UL, Assert.Single(restored.ReadIntegrations().Cards.Values).MessageId);
            Assert.Equal(new ulong[] { 123 }, new ChannelStore(path, restored).List());
            var next = await restoredLib.ChangeAsync(17, d => { int id = d.NextId++; d.Books.Add(new Book(id, 17, "Next", "Author", 100, DateTimeOffset.UtcNow)); return id; });
            Assert.True(next > deleted);
            Assert.True(restored.Probe());
            await restoredLib.ChangeAsync(18, d => { d.Books.Add(new(d.NextId++, 18, "Other", "Author", 100, DateTimeOffset.UtcNow)); return true; });
            await restored.ErasePersonalDataAsync(17, PersonalDataCategories.All);
            Assert.Empty(await restoredLib.ReadAsync(17, d => d.Books));
            Assert.Single(await restoredLib.ReadAsync(18, d => d.Books));
            Assert.Empty(restored.Read(d => d.Reminders));
            Assert.False(restored.ReadProfile(17).ShareStats);
            Assert.Empty(restored.Read(d => d.Social.BingoEntries, includeSocial: true));
            Assert.True(restored.Probe());
            Assert.Single(restored.ReadIntegrations().BookPosts);
            Assert.Single(restored.ReadIntegrations().Cards);
        }
        finally { await Clean(); Directory.Delete(dir, true); }
    }
}
