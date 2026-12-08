using OazaBot.Infrastructure;
using OazaBot.Infrastructure.Persistence;
using Xunit;
using OazaBot.Features.ReadingEvents;

public sealed class ReadingEventTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 5);
    [Fact]
    public void SessionsRequireOptInAndExistingMappingsAndCancelReminders()
    {
        var d = new CommunityData();
        var s = d.Integrations;
        s.Set(IntegrationSlot.ReadingSessionAnnouncements, 10);
        s.Set(IntegrationSlot.ReadingSessionChat, 11);
        Assert.Throws<ArgumentException>(() => ReadingEventRules.CreateSession(s, "Book", Now.AddDays(1), Now));
        s.Club = new(ReadingSessions: true);
        var r = ReadingEventRules.CreateSession(s, "Book", Now.AddDays(1), Now);
        Assert.True(ReadingEventRules.SessionMapped(s, r));
        var due = ReadingEventRules.ReminderDue(r, Now);
        CommunityRules.AddReminder(d, 1, 0, due, ReadingEventRules.ReminderText(r));
        CommunityRules.AddReminder(d, 2, 0, due, "Unrelated");
        ReadingEventRules.CancelSession(d, r.Id, false);
        Assert.True(ReadingEventRules.Session(s, r.Id).Cancelled);
        Assert.Equal("Unrelated", Assert.Single(d.Reminders).Text);
        Assert.Throws<ArgumentException>(() => ReadingEventRules.ReminderDue(ReadingEventRules.Session(s, r.Id), Now));
        s.Set(IntegrationSlot.ReadingSessionChat, 12);
        Assert.False(ReadingEventRules.SessionMapped(s, r));
        Assert.Single(s.Snapshot().ReadingSessions);
    }
    [Fact]
    public void JournalValidatesOwnFinishedBooksAndGoals()
    {
        var book = new Book(1, 1, "Title", "Author", 200, Now, "przeczytana", Note: "private");
        Assert.DoesNotContain("private", ReadingEventRules.BookEntry(book, 1, Today));
        Assert.Throws<ArgumentException>(() => ReadingEventRules.BookEntry(book, 2, Today));
        Assert.Throws<ArgumentException>(() => ReadingEventRules.BookEntry(book with { Status = "planowana" }, 1, Today));
        var goal = new ReadingChallenge(2, 1, "Goal", false, false, 10, Today.AddDays(-10), Today);
        Assert.Throws<ArgumentException>(() => ReadingEventRules.ChallengeEntry(goal, 1, 9));
        Assert.Contains("Goal", ReadingEventRules.ChallengeEntry(goal, 1, 10));
        Assert.Throws<ArgumentException>(() => ReadingEventRules.ChallengeEntry(goal with { Group = true }, 1, 10));
    }
    [Fact]
    public void JournalReservationsAreDurableOwnerScopedAndErasable()
    {
        var d = new CommunityData();
        d.Integrations.Set(IntegrationSlot.BookJournal, 10);
        Assert.Throws<ArgumentException>(() => ReadingEventRules.ReserveJournal(d, 1, 10, "book:1", Now));
        d.Integrations.Club = new(JournalSharing: true);
        var r = ReadingEventRules.ReserveJournal(d, 1, 10, "book:1", Now);
        Assert.Throws<ArgumentException>(() => ReadingEventRules.ReserveJournal(d, 1, 10, "book:1", Now));
        ReadingEventRules.ReserveJournal(d, 2, 10, "book:1", Now);
        Assert.True(ReadingEventRules.CompleteJournal(d.Social, r, 123));
        Assert.False(ReadingEventRules.CompleteJournal(d.Social, r, 456));
        var parts = SocialPartitions.Encode(d.Social);
        Assert.Equal(2, SocialPartitions.Decode(parts).JournalPublications.Count);
        parts.Remove("journal");
        Assert.Empty(SocialPartitions.Decode(parts).JournalPublications);
        PersonalDataRules.Erase(d, 1, PersonalDataCategories.Library);
        Assert.Equal(2UL, Assert.Single(d.Social.JournalPublications).Owner);
        Assert.Equal(Feature.Library, FeatureAccessService.SocialAction(["jpub"]));
    }
    [Fact]
    public void ChronicleFiltersPrivateChallengesAndDisabledSources()
    {
        var d = new CommunityData();
        d.Integrations.Club = new(ReadingSessions: true);
        d.Integrations.Set(IntegrationSlot.ReadingSessionAnnouncements, 10);
        d.Integrations.Set(IntegrationSlot.ReadingSessionChat, 11);
        ReadingEventRules.CreateSession(d.Integrations, "Book", Now.AddHours(1), Now);
        d.Social.Challenges.Add(new(1, 1, "private", false, false, 1, Today.AddDays(-4), Today.AddDays(-1)));
        d.Social.Challenges.Add(new(2, 1, "group", true, false, 1, Today.AddDays(-4), Today.AddDays(-1)));
        d.Social.Boards.Add(new(3, "Board", ["category"], Today.AddDays(-4), Today.AddDays(-1)));
        var start = new DateOnly(2026, 12, 1);
        Assert.Equal(new ReadingChronicle(1, 1, 1, 0), ReadingEventRules.Chronicle(d, start, Today, Today, true, true, true, false));
        Assert.Equal(new ReadingChronicle(0, 0, 0, 0), ReadingEventRules.Chronicle(d, start, Today, Today, false, false, false, false));
    }
}
