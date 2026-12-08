using OazaBot.Infrastructure;
using Xunit;
public sealed class CommunityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string PathToData => Path.Combine(_dir, "community.json");
    [Theory]
    [InlineData(60, true)]
    [InlineData(1440, true)]
    [InlineData(4320, true)]
    [InlineData(10080, true)]
    [InlineData(42, false)]
    public void ArchiveValidation(int value, bool expected) => Assert.Equal(expected, CommunityRules.ValidArchive(value));
    [Fact]
    public void ThreadTemplateIsSafeLength()
    {
        Assert.Equal("Czytelnik na recenzje", CommunityRules.ThreadName("{user} na {channel}", "Czytelnik", "recenzje"));
        Assert.Equal(100, CommunityRules.ThreadName(new string('a', 120), "u", "c").Length);
    }
    [Fact]
    public void StoreSurvivesRestartAndRollsBackOnFailure()
    {
        var s = new CommunityStore(PathToData);
        s.Change(d => d.Threads[1] = new ThreadSettings("Test {user}", 60, "Witaj"));
        Assert.Throws<ArgumentException>(() => s.Change<bool>(d => { d.Threads.Clear(); throw new ArgumentException(); }));
        var loaded = new CommunityStore(PathToData);
        Assert.Equal(60, loaded.Read(d => d.Threads[1].ArchiveMinutes));
        var snapshot = loaded.Read(d => d.Threads);
        snapshot.Clear();
        Assert.Single(loaded.Read(d => d.Threads));
    }
    [Fact]
    public async Task ConcurrentWritesAreNotLost()
    {
        var s = new CommunityStore(PathToData);
        await Task.WhenAll(Enumerable.Range(1, 30).Select(i => Task.Run(() => s.Change(d => d.Threads.TryAdd((ulong)i, new ThreadSettings())))));
        Assert.Equal(30, new CommunityStore(PathToData).Read(d => d.Threads.Count));
    }
    [Fact]
    public void GroupReminderCancellationRequiresCurrentAdministration()
    {
        var d = new CommunityData();
        var id = CommunityRules.AddReminder(d, 1, 123, DateTimeOffset.UtcNow.AddDays(1), "group");
        Assert.False(CommunityRules.CancelReminder(d, id, 1, false));
        Assert.False(CommunityRules.CancelReminder(d, id, 2, false));
        Assert.True(CommunityRules.CancelReminder(d, id, 2, true));
    }
    [Fact]
    public void RemindersBelongToTheirOwner()
    {
        var d = new CommunityData();
        var id = CommunityRules.AddReminder(d, 1, 0, DateTimeOffset.UtcNow, "test");
        Assert.False(CommunityRules.CancelReminder(d, id, 2, false));
        Assert.False(CommunityRules.CancelReminder(d, id, 2, true));
        Assert.True(CommunityRules.CancelReminder(d, id, 1, false));
    }
    [Fact]
    public void VoteIsSingleAndCanBeChanged()
    {
        var d = new CommunityData();
        d.Proposals.Add(new Proposal(1, 1, "A", "B"));
        d.Proposals.Add(new Proposal(2, 2, "C", "D"));
        Assert.False(CommunityRules.Vote(d, 1, 1));
        d.VotingOpen = true;
        Assert.False(CommunityRules.Vote(d, 1, 99));
        Assert.True(CommunityRules.Vote(d, 1, 1));
        Assert.True(CommunityRules.Vote(d, 1, 2));
        Assert.Single(d.Votes);
        Assert.Equal(2, d.Votes[1]);
    }
    [Fact]
    public void DailyUsesLocalDayAndTime()
    {
        var d = new DailySettings(1, "10:00");
        var morning = new DateTimeOffset(2026, 12, 4, 9, 59, 0, TimeSpan.FromHours(1));
        Assert.False(CommunityRules.DailyDue(d, morning));
        Assert.True(CommunityRules.DailyDue(d, morning.AddMinutes(1)));
        Assert.False(CommunityRules.DailyDue(d with
        {
            LastDate = "2026-12-04"
        }, morning.AddHours(1)));
    }
    [Fact]
    public void StatisticsOnlyIncludeOwnersBooksAndYear()
    {
        var d = new CommunityData();
        var now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        d.Books.AddRange([new Book(1, 1, "A", "B", 200, now), new Book(2, 2, "C", "D", 100, now), new Book(3, 1, "E", "F", 50, now.AddYears(-1))]);
        Assert.Equal((1, 200L), CommunityRules.Stats(d, 1, 2026));
    }
    [Fact]
    public void RecurrenceSkipsMissedIntervalsAndKeepsAnchor()
    {
        var due = new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero);
        var r = new Reminder(1, 1, 0, due.AddMinutes(5), "test", 1, 1440, due);
        var next = CommunityRules.NextReminder(r, due.AddDays(3).AddMinutes(10))!;
        Assert.Equal(due.AddDays(4), next.Due);
        Assert.Equal(0, next.Attempts);
        Assert.Null(CommunityRules.NextReminder(r with
        {
            RepeatMinutes = 0
        }, due));
    }
    [Fact]
    public void LocalDatesRejectAmbiguousAndMissingTimes()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        Assert.True(CommunityRules.TryLocalDate("2027-01-15 18:00", zone, out var winter));
        Assert.Equal(TimeSpan.FromHours(1), winter.Offset);
        Assert.False(CommunityRules.TryLocalDate("2027-03-28 02:30", zone, out _));
        Assert.False(CommunityRules.TryLocalDate("2027-10-31 02:30", zone, out _));
        Assert.True(CommunityRules.TryLocalDate("2027-10-31 02:30 +01:00", zone, out _));
    }
    [Fact]
    public void StatsExcludeUnfinishedAndLegacyBooksRemainCompleted()
    {
        var d = new CommunityData();
        var now = DateTimeOffset.UtcNow;
        d.Books.Add(new Book(1, 1, "A", "B", 200, now, "czytana", 40));
        d.Books.Add(new Book(2, 1, "C", "D", 100, now));
        Assert.Equal((1, 100L), CommunityRules.Stats(d, 1, now.Year));
        Assert.Equal("planowana", CommunityRules.BookStatus("TBR"));
        var old = System.Text.Json.JsonSerializer.Deserialize<Book>("""{"Id":3,"Owner":1,"Title":"A","Author":"B","Pages":42,"Finished":"2026-01-01T00:00:00+00:00"}""")!;
        Assert.Equal("przeczytana", old.Status);
    }
    [Fact]
    public void ClosingVoteArchivesOnceAndRejectsLateVotes()
    {
        var d = new CommunityData { VotingOpen = true };
        d.Proposals.Add(new Proposal(1, 1, "A", "B"));
        d.Proposals.Add(new Proposal(2, 2, "C", "D"));
        Assert.True(CommunityRules.Vote(d, 1, 2));
        Assert.True(CommunityRules.CloseVoting(d, DateTimeOffset.UtcNow));
        Assert.False(CommunityRules.CloseVoting(d, DateTimeOffset.UtcNow));
        Assert.Single(d.ClubHistory);
        Assert.Equal(1, d.ClubHistory[0].Counts[2]);
        Assert.False(CommunityRules.Vote(d, 1, 1));
        d.VotingOpen = true;
        d.VotingDeadline = DateTimeOffset.UtcNow.AddMinutes(-1);
        Assert.False(CommunityRules.Vote(d, 1, 1));
    }
    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }
}
