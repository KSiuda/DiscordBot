using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.ReadingEvents;
using OazaBot.Features.NextRead;

public sealed class ReleaseAccessTests
{
    [Fact]
    public void ProfileAndLibraryRequireBothSidesAndCurrentConsent()
    {
        var p = new ReaderProfile(ShareProfile: true, ShareLibrary: true);
        Assert.True(ReleaseAccessRules.CanViewShelf(p, true, true, true, true));
        Assert.False(ReleaseAccessRules.CanViewProfile(p, true, false));
        Assert.False(ReleaseAccessRules.CanViewShelf(p, true, true, true, false));
        Assert.False(ReleaseAccessRules.CanViewShelf(p, true, true, false, true));
        Assert.False(ReleaseAccessRules.CanViewShelf(p with
        {
            ShareLibrary = false
        }, true, true, true, true));
        Assert.False(ReleaseAccessRules.CanViewProfile(p with
        {
            ShareProfile = false
        }, true, true));
    }
    [Fact]
    public void StatisticsExcludeIneligibleAndNonConsentingOwners()
    {
        var d = new SocialData();
        d.Profiles[1] = new(ShareStats: true);
        d.Profiles[2] = new(ShareStats: true);
        d.Profiles[3] = new();
        Assert.Equal(new ulong[] { 1 }, ReleaseAccessRules.StatisticsOwners(d, id => id != 2));
    }
    [Fact]
    public void ClosedPollRemainsAvailableToVotersNotBystanders()
    {
        var now = DateTimeOffset.UtcNow;
        var p = new NextReadPoll(1, 1, 10, now.AddMinutes(1), [new(1, "Book", "Author"), new(2, "Other", "Author")], new() { { 2, 1 } });
        Assert.True(ReleaseAccessRules.PollVisible(p, 3, now));
        var closed = p with
        {
            Closed = true
        };
        Assert.True(ReleaseAccessRules.PollVisible(closed, 1, now));
        Assert.True(ReleaseAccessRules.PollVisible(closed, 2, now));
        Assert.False(ReleaseAccessRules.PollVisible(closed, 3, now));
    }
    [Fact]
    public void SessionDeliveryRequiresCurrentMappingPermissionsAndFutureSession()
    {
        var now = DateTimeOffset.UtcNow;
        var d = new CommunityData();
        var s = d.Integrations;
        s.Club = new(ReadingSessions: true);
        s.Set(IntegrationSlot.ReadingSessionAnnouncements, 10);
        s.Set(IntegrationSlot.ReadingSessionChat, 11);
        var r = ReadingEventRules.CreateSession(s, "Book", now.AddHours(2), now);
        Assert.Equal(r.Id, ReleaseAccessRules.SessionId(ReadingEventRules.ReminderText(r)));
        Assert.Null(ReleaseAccessRules.SessionId("ordinary"));
        Assert.True(ReleaseAccessRules.SessionReminderAllowed(s, r.Id, now, _ => true));
        Assert.False(ReleaseAccessRules.SessionReminderAllowed(s, r.Id, now, id => id != 11));
        Assert.False(ReleaseAccessRules.SessionReminderAllowed(s, r.Id, r.Start, _ => true));
        s.Club = s.Club with
        {
            ReadingSessions = false
        };
        Assert.False(ReleaseAccessRules.SessionReminderAllowed(s, r.Id, now, _ => true));
        s.Club = s.Club with
        {
            ReadingSessions = true
        };
        CommunityRules.AddReminder(d, 1, 0, now.AddHours(1), "Edited", readingSessionId: r.Id);
        d.ReminderDeliveries.Add(new(7, 1, "Edited", now.AddDays(1), r.Id));
        ReadingEventRules.CancelSession(d, r.Id, false);
        Assert.Empty(d.Reminders);
        Assert.Empty(d.ReminderDeliveries);
        Assert.False(ReleaseAccessRules.SessionReminderAllowed(s, r.Id, now, _ => true));
    }
}
