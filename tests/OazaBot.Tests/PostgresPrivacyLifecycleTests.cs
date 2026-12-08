using System.Globalization;
using System.Text.Json;
using Npgsql;
using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Infrastructure.Persistence;

[Collection("PostgreSQL schema")]
public sealed class PostgresPrivacyLifecycleTests
{
    [Fact]
    [Trait("Category", "PostgreSQL")]
    public async Task ExportSelectiveEraseFullEraseAndRestoreDoNotExposeOrResurrectData()
    {
        var connection = TestEnvironment.RequirePostgres();
        var guild = (ulong)Random.Shared.NextInt64(100, long.MaxValue - 2);
        var otherGuild = guild + 1;
        const ulong owner = 1, otherOwner = 2;
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "unused.json");
        var now = DateTimeOffset.UtcNow;
        var created = new List<ulong>();
        async Task Clean(ulong id)
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var cmd = new NpgsqlCommand("""
                DELETE FROM oazabot_library_v2 WHERE scope=@scope;
                DELETE FROM oazabot_library_owners_v2 WHERE scope=@scope;
                DELETE FROM oazabot_bingo_v1 WHERE scope=@scope;
                DELETE FROM oazabot_social_parts_v2 WHERE scope=@scope;
                DELETE FROM oazabot_social_v1 WHERE scope=@scope;
                DELETE FROM oazabot_items_v1 WHERE scope=@scope;
                DELETE FROM oazabot_state_v1 WHERE scope=@scope;
                """, db);
            cmd.Parameters.AddWithValue("scope", id.ToString(CultureInfo.InvariantCulture));
            await cmd.ExecuteNonQueryAsync();
        }
        try
        {
            // The test uses only generated scopes in the disposable CI database.
            var persistence = new PostgresCommunityPersistence(connection, guild, true);
            var store = new CommunityStore(path, persistence);
            Assert.Empty(store.Read(d => d.Reminders));
            Assert.Empty(await new PostgresLibraryRepository(connection, guild).AllAsync());
            created.Add(guild);
            var library = new LibraryRepository(store, new PostgresLibraryRepository(connection, guild));
            var otherStore = new CommunityStore(path, new PostgresCommunityPersistence(connection, otherGuild, true));
            Assert.Empty(otherStore.Read(d => d.Reminders));
            Assert.Empty(await new PostgresLibraryRepository(connection, otherGuild).AllAsync());
            created.Add(otherGuild);
            var otherLibrary = new LibraryRepository(otherStore, new PostgresLibraryRepository(connection, otherGuild));
            async Task SeedBook(LibraryRepository target, ulong user, string title)
            {
                await target.ChangeAsync(user, d => { d.Books.Add(new Book(d.NextId++, user, title, "Synthetic author", 100, now)); return true; });
            }
            await SeedBook(library, owner, "PRIVATE_BOOK");
            await SeedBook(library, otherOwner, "OTHER_READER");
            await SeedBook(otherLibrary, owner, "OTHER_GUILD");
            await store.ChangeAsync(d => { CommunityRules.AddReminder(d, owner, 0, now.AddDays(1), "PRIVATE_REMINDER"); CommunityRules.AddReminder(d, otherOwner, 0, now.AddDays(1), "OTHER_REMINDER"); return true; });
            await store.ChangeSocialAsync(d => { d.Social.Profiles[owner] = new(Bio: "PRIVATE_PROFILE"); d.Social.Profiles[otherOwner] = new(Bio: "OTHER_PROFILE"); return true; });
            await otherStore.ChangeSocialAsync(d => { d.Social.Profiles[owner] = new(Bio: "OTHER_GUILD_PROFILE"); return true; });

            var export = JsonSerializer.Serialize(new
            {
                Books = await library.ReadAsync(owner, d => d.Books.ToArray()),
                Data = store.ExportOwnData(owner)
            });
            Assert.Contains("PRIVATE_BOOK", export);
            Assert.Contains("PRIVATE_REMINDER", export);
            Assert.Contains("PRIVATE_PROFILE", export);
            Assert.DoesNotContain("OTHER_", export);
            var old = await persistence.ExportAsync();
            Assert.Contains(old.Community.Books, b => b.Owner == owner && b.Title == "PRIVATE_BOOK");

            var ledgerPath = Path.Combine(root, "ledger");
            var fixture = new TestErasureLedger(ledgerPath);
            var ledger = fixture.Open();
            var gate = new PersonalOperationGate();
            var service = new PersonalErasureService(guild, store, gate, ledger, _ => { });
            // Self-service runs inside one admitted Discord interaction; the operator call below has none.
            using (var interaction = gate.TryEnter(owner))
            {
                Assert.NotNull(interaction);
                await service.EraseAsync(owner, PersonalDataCategories.Library, true);
            }
            Assert.Empty(await library.ReadAsync(owner, d => d.Books));
            Assert.Equal("PRIVATE_PROFILE", store.ReadProfile(owner).Bio);
            Assert.Contains(store.Read(d => d.Reminders), r => r.Owner == owner);
            // Operator deletion of a former member uses the same service without a Discord member lookup.
            await service.EraseAsync(owner, PersonalDataCategories.All, false);
            var reopened = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild, true));
            Assert.DoesNotContain(reopened.Read(d => d.Reminders), r => r.Owner == owner);
            Assert.Equal("OTHER_PROFILE", reopened.ReadProfile(otherOwner).Bio);
            Assert.Empty(await library.ReadAsync(owner, d => d.Books));
            Assert.Equal("OTHER_READER", await library.ReadAsync(otherOwner, d => d.Books.Single().Title));
            Assert.Equal("OTHER_GUILD", await otherLibrary.ReadAsync(owner, d => d.Books.Single().Title));
            Assert.Equal("OTHER_GUILD_PROFILE", otherStore.ReadProfile(owner).Bio);
            var restartedLedger = fixture.Open();
            Assert.False(restartedLedger.HasPending(guild, owner, reopened));
            var sanitized = restartedLedger.SanitizeBackup(old);
            Assert.DoesNotContain(sanitized.Community.Books, b => b.Owner == owner);
            Assert.DoesNotContain(sanitized.Community.Reminders, r => r.Owner == owner);
            Assert.False(sanitized.Community.Social.Profiles.ContainsKey(owner));
            Assert.Contains(old.Community.Books, b => b.Owner == owner); // original immutable backup still exists
            Assert.Throws<InvalidOperationException>(() => new PostgresCommunityPersistence(connection, guild, true).Restore(sanitized));

            // Only the generated scope is cleared, simulating a restore into an empty isolated database.
            await Clean(guild);
            new PostgresCommunityPersistence(connection, guild, true).Restore(sanitized);
            var restored = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild, true));
            var restoredLibrary = new LibraryRepository(restored, new PostgresLibraryRepository(connection, guild));
            var restoredService = new PersonalErasureService(guild, restored, new(), restartedLedger, _ => { });
            await restoredService.ReplayAsync();
            Assert.False(restoredService.Pending(owner));
            Assert.Empty(await restoredLibrary.ReadAsync(owner, d => d.Books));
            Assert.Equal("OTHER_READER", await restoredLibrary.ReadAsync(otherOwner, d => d.Books.Single().Title));
            Assert.DoesNotContain(restored.Read(d => d.Reminders), r => r.Owner == owner);
            Assert.Contains(restored.Read(d => d.Reminders), r => r.Owner == otherOwner);
            Assert.Equal("OTHER_PROFILE", restored.ReadProfile(otherOwner).Bio);
            Assert.Equal("OTHER_GUILD", await otherLibrary.ReadAsync(owner, d => d.Books.Single().Title));
        }
        finally
        {
            foreach (var id in created)
                await Clean(id);
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
