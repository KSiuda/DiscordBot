using OazaBot.Infrastructure;
using Xunit;
using System.Text;
using System.Xml.Linq;
using Npgsql;
using System.Globalization;
using OazaBot.Infrastructure.Persistence;

[Collection("PostgreSQL schema")]
public sealed class SocialTests
{
    private static readonly DateOnly Start = new(2026, 12, 1), End = new(2026, 12, 31);
    private static Book Book(int id, ulong owner, string title = "Title", string status = "przeczytana") => new(id, owner, title, "Author", 200, new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero), status);
    [Fact]
    public void PrivacyIsOptInAndLibraryRevokedWithProfile()
    {
        var d = new SocialData();
        Assert.Throws<ArgumentException>(() => SocialRules.PublicProfile(d, 1));
        SocialRules.SetProfile(d, 1, new(true, true, true, "bio"));
        Assert.True(SocialRules.PublicProfile(d, 1).ShareLibrary);
        SocialRules.SetProfile(d, 1, SocialRules.Profile(d, 1) with
        {
            ShareProfile = false
        });
        Assert.False(SocialRules.Profile(d, 1).ShareLibrary);
        Assert.True(SocialRules.Profile(d, 1).ShareStats);
        Assert.Throws<ArgumentException>(() => SocialRules.PublicProfile(d, 1));
        SocialRules.Erase(d, 1);
        Assert.Empty(d.Profiles);
    }
    [Fact]
    public void BuddyMembershipAndProgressRequireParticipation()
    {
        var d = new CommunityData();
        var id = SocialRules.CreateBuddy(d, 1, Book(3, 1), 42);
        Assert.Throws<ArgumentException>(() => SocialRules.SetProgress(d.Social, id, 2, 20));
        SocialRules.JoinBuddy(d.Social, id, 2);
        SocialRules.JoinBuddy(d.Social, id, 2);
        Assert.Equal(2, d.Social.BuddyMembers.Count);
        SocialRules.SetProgress(d.Social, id, 2, 50);
        Assert.Equal(50, d.Social.BuddyMembers.Single(x => x.User == 2).Progress);
        Assert.Throws<ArgumentException>(() => SocialRules.SetProgress(d.Social, id, 2, 101));
        SocialRules.Erase(d.Social, 1);
        Assert.Equal(2UL, Assert.Single(d.Social.Buddies).Owner);
        Assert.Equal(2UL, Assert.Single(d.Social.BuddyMembers).User);
        SocialRules.Erase(d.Social, 2);
        Assert.Empty(d.Social.Buddies);
        Assert.Empty(d.Social.BuddyMembers);
    }
    [Fact]
    public void BingoValidatesPeriodOwnerDuplicatesAndLines()
    {
        var d = new CommunityData();
        var id = SocialRules.CreateBoard(d, "December", string.Join("\n", Enumerable.Range(1, 9).Select(i => "Category " + i)), Start, End);
        var board = SocialRules.Board(d.Social, id);
        Assert.Throws<ArgumentException>(() => SocialRules.Assign(d.Social, id, 1, 0, Book(1, 2), Start));
        Assert.Throws<ArgumentException>(() => SocialRules.Assign(d.Social, id, 1, 0, Book(1, 1, status: "planowana"), Start));
        Assert.Throws<ArgumentException>(() => SocialRules.Assign(d.Social, id, 1, 0, Book(1, 1), End.AddDays(1)));
        for (int i = 0; i < 3; i++)
            SocialRules.Assign(d.Social, id, 1, i, Book(i + 1, 1, "Title " + i), Start.AddDays(5));
        Assert.Equal(1, SocialRules.Lines(board, d.Social.BingoEntries));
        Assert.Throws<ArgumentException>(() => SocialRules.Assign(d.Social, id, 1, 3, Book(1, 1, "Title 0"), Start));
        SocialRules.Assign(d.Social, id, 2, 0, Book(1, 2), Start.AddDays(5));
        var snapshot = d.Snapshot();
        snapshot.Social.Boards[0].Categories[0] = "Changed";
        Assert.Equal("Category 1", board.Categories[0]);
        Assert.Equal(3, d.Social.BingoEntries.Count(x => x.Owner == 1));
    }
    [Fact]
    public void SvgEscapesUntrustedTextAndIsSelfContained()
    {
        var board = new BingoBoard(1, "<script>alert(1)</script>", Enumerable.Repeat("A & B", 9).ToArray(), Start, End);
        var entries = new[] { new BingoEntry(1, 1, 0, 1, "<image onload='x'>", "A & B", null) };
        var xml = XDocument.Parse(Encoding.UTF8.GetString(BingoGraphic.Render(board, entries)));
        Assert.Equal("svg", xml.Root!.Name.LocalName);
        Assert.DoesNotContain(xml.Descendants(), x => x.Name.LocalName is "script" or "image");
        Assert.Contains("A & B", xml.Root.Value);
    }
    [Fact]
    public void ChallengeAndTotalsExcludeNonparticipantsAndUnknownDates()
    {
        var d = new CommunityData();
        var id = SocialRules.CreateChallenge(d, 1, "Goal", false, false, 10, Start, End);
        Assert.Throws<ArgumentException>(() => SocialRules.Challenge(d.Social, id, 2));
        var group = SocialRules.CreateChallenge(d, 1, "Group", true, true, 2000, Start, End);
        SocialRules.JoinChallenge(d.Social, group, 2, Start);
        Assert.Equal(2, d.Social.ChallengeMembers.Count(x => x.Challenge == group));
        var books = new[] { Book(1, 1), Book(2, 2), Book(3, 3), Book(4, 1, status: "czytana"), Book(5, 1) with { Finished = DateTimeOffset.MinValue } };
        Assert.Equal(new ReadingTotals(2, 2, 400), SocialRules.Totals(books, new() { 1, 2 }, Start, End));
    }
    [Fact]
    public void CatalogueParsesOnlyKnownDatesAndSafeLinks()
    {
        var result = ContestCatalog.Parse("""
            {"updated":"2026-12-02","entries":[{"id":"k1","title":"Test","deadline":"2027-01-01","categories":["Proza"],"link":"https://example.com/rules"},{"id":"k2","title":"No date","deadline":null},{"id":"k3","title":"Unsafe","deadline":"2027-02-01","link":"javascript:alert(1)"}]}
            """);
        Assert.Equal(2, result.Entries.Count);
        Assert.Equal("Proza", result.Entries[0].Category);
        Assert.Equal(ContestCatalog.Site, result.Entries[1].Link);
    }
    [Fact]
    public async Task CoreWritesDoNotReplaceSocialDataAndJsonRemainsCompatible()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "social.json");
        try
        {
            var store = new CommunityStore(path);
            int board = await store.ChangeSocialAsync(d =>
            {
                SocialRules.SetProfile(d.Social, 1, new(true, true, true));
                int id = SocialRules.CreateBoard(d, "Bingo", string.Join("\n", Enumerable.Range(1, 9).Select(i => "Category " + i)), Start, End);
                SocialRules.Assign(d.Social, id, 1, 0, Book(1, 1), Start.AddDays(5));
                return id;
            });
            var returned = await store.ChangeAsync(d => { d.Questions.Add("Question"); return d; });
            returned.Social.Profiles.Clear();
            Assert.True(store.ReadSocial(d => SocialRules.Profile(d.Social, 1).ShareLibrary));
            Assert.Empty(store.ReadBingo(board, 2).Entries);
            var view = store.ReadBingo(board, 1);
            view.Board.Categories[0] = "changed";
            Assert.Equal("Category 1", store.ReadBingo(board, 1).Board.Categories[0]);
            var reopened = new CommunityStore(path);
            Assert.Single(reopened.ReadBingo(board, 1).Entries);
            Assert.Single(reopened.Read(d => d.Questions));
            var backup = await reopened.ExportAsync(10, new ChannelStore(Path.Combine(dir, "channels.json")));
            Assert.Single(backup.Community.Social.BingoEntries);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
    [Fact]
    [Trait("Category", "PostgreSQL")]
    public async Task PostgresAggregatesOnlyConsentedOwnersAndPersistsSocialData()
    {
        var connection = TestEnvironment.RequirePostgres();
        var guild = (ulong)Random.Shared.NextInt64(1, long.MaxValue - 1);
        var scope = guild.ToString(CultureInfo.InvariantCulture);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "absent.json");
        try
        {
            var store = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild, true));
            var repo = new LibraryRepository(store, new PostgresLibraryRepository(connection, guild));
            foreach (ulong owner in new ulong[] { 1, 2, 3 })
                await repo.ChangeAsync(owner, d => { d.Books.Add(Book(d.NextId++, owner)); return true; });
            int board = await store.ChangeSocialAsync(d => { SocialRules.SetProfile(d.Social, 1, new(true, true, true)); SocialRules.SetProfile(d.Social, 2, new(false, false, true)); var id = SocialRules.CreateBoard(d, "Bingo", string.Join("\n", Enumerable.Range(1, 9).Select(i => "Category " + i)), Start, End); SocialRules.Assign(d.Social, id, 1, 0, Book(1, 1), Start.AddDays(5)); d.Social.ContestWatch = new(12, "all", ["k01"], "revision"); return id; });
            await store.ChangeAsync(d => { d.Questions.Add("test"); d.Access.LevelRoles[10] = 21; d.Access.Minimum[Feature.Library] = 21; d.Access.ClubRoleId = 90; return true; });
            // Simulate v1 storage before migration, then verify the same live data and revision fence.
            await using (var db = new NpgsqlConnection(connection))
            {
                await db.OpenAsync();
                var original = store.Read(d => d.Social, includeSocial: true);
                var payload = System.Text.Json.JsonSerializer.Serialize(original.Snapshot(includeEntries: false));
                await using var cmd = new NpgsqlCommand("DELETE FROM oazabot_social_parts_v2 WHERE scope=@scope; DELETE FROM oazabot_items_v1 WHERE scope=@scope AND kind=\u0027social-v2\u0027; INSERT INTO oazabot_social_v1(scope,payload) VALUES(@scope,@payload); INSERT INTO oazabot_items_v1(scope,kind,id,owner,payload) VALUES(@scope,\u0027social-v1\u0027,0,\u0027\u0027,\u0027{}\u0027) ON CONFLICT DO NOTHING;", db);
                cmd.Parameters.AddWithValue("scope", scope);
                cmd.Parameters.AddWithValue("payload", payload);
                await cmd.ExecuteNonQueryAsync();
            }
            var reopened = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild, true));
            Assert.False(await store.ProbeAsync());
            var owners = reopened.ReadSocial(d => d.Social.Profiles.Where(p => p.Value.ShareStats).Select(p => p.Key).ToHashSet());
            Assert.Equal(new ReadingTotals(2, 2, 400), await repo.TotalsAsync(owners, Start, End));
            Assert.True(reopened.ReadSocial(d => SocialRules.PublicProfile(d.Social, 1).ShareLibrary));
            Assert.Throws<ArgumentException>(() => reopened.ReadSocial(d => SocialRules.PublicProfile(d.Social, 3)));
            var backup = await reopened.ExportAsync(guild, new ChannelStore(path, reopened));
            Assert.Equal(2, backup.Community.Social.Profiles.Count);
            Assert.Single(backup.Community.Social.BingoEntries);
            Assert.Single(reopened.ReadBingo(board, 1).Entries);
            Assert.Empty(reopened.ReadBingo(board, 2).Entries);
            Assert.Equal("k01", backup.Community.Social.ContestWatch!.Seen.Single());
            await reopened.ChangeSocialAsync(d => { SocialRules.Assign(d.Social, board, 1, 0, Book(2, 1, "Changed"), Start.AddDays(5)); return true; });
            await reopened.ChangeAccessAsync(123, p => p.Set(Feature.Bingo, AccessMode.Roles, [11]));
            var final = new CommunityStore(path, new PostgresCommunityPersistence(connection, guild, true));
            Assert.Equal(123UL, final.RecentAccessAudit().Single().Actor);
            Assert.Equal(new ulong[] { 11 }, final.ReadAccess().Rule(Feature.Bingo).RoleIds);
            Assert.Equal("Changed", final.ReadBingo(board, 1).Entries.Single().Title);
            Assert.Equal(new ulong[] { 90 }, final.ReadAccess().Rule(Feature.BookClub).RoleIds);
            Assert.True(FeatureAccessService.Evaluate(final.ReadAccess(), Feature.Library, new ulong[] { 10 }).Allowed);
            Assert.False(FeatureAccessService.Evaluate(final.ReadAccess(), Feature.Library, Array.Empty<ulong>()).Allowed);
            Assert.Equal(new ulong[] { 90 }, (await final.ExportAsync(guild, new ChannelStore(path, final))).Community.Access.Rule(Feature.BookClub).RoleIds);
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
