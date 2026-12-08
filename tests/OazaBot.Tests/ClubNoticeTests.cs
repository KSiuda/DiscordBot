using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.BookClub.Publication;

public sealed class ClubNoticeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Start = Now.AddHours(24);
    private static CommunityData Data() => new() { CurrentClubBook = new(1, 10, "Book", "Author"), Meeting = new(99, 1, Start) };
    private static ClubNoticeReservation Notice(ClubNoticeKind kind) => new("token", 1, 10, 1, 99, Start, kind);

    [Fact]
    public void DefaultsOffAndReminderWindowIsBounded()
    {
        var s = new ClubOptions();
        Assert.False(s.MeetingAnnouncements);
        Assert.Equal(0, s.MeetingReminderMinutes);
        Assert.False(ClubNoticeRules.Due(s, Start, Now));
        s = s.Set(ClubOption.MeetingReminderMinutes, "1440");
        Assert.True(ClubNoticeRules.Due(s, Start, Now));
        Assert.False(ClubNoticeRules.Due(s, Start, Now.AddMinutes(-1)));
        Assert.False(ClubNoticeRules.Due(s, Start, Now.AddMinutes(15)));
        Assert.False(ClubNoticeRules.Due(s, Start, Start));
        Assert.False(ClubNoticeRules.Enabled(s, ClubNoticeKind.Announcement));
        Assert.Throws<ArgumentException>(() => s.Set(ClubOption.MeetingReminderMinutes, "10081"));
    }

    [Fact]
    public void ReservationPreventsDuplicatesAndIndependentKindsCanBePublished()
    {
        var d = Data();
        var a = Notice(ClubNoticeKind.Announcement);
        var r = Notice(ClubNoticeKind.Reminder) with
        {
            Token = "other"
        };
        d.Integrations.Set(IntegrationSlot.ClubAnnouncements, 10);
        Assert.False(ClubNoticeRules.Reserve(d, a, Now));
        d.Integrations.Club = new(MeetingAnnouncements: true, MeetingReminderMinutes: 1440);
        Assert.True(ClubNoticeRules.Reserve(d, a, Now));
        Assert.Equal(a, d.Snapshot().Integrations.PendingClubNotice);
        Assert.False(ClubNoticeRules.Reserve(d, r, Now));
        Assert.True(ClubNoticeRules.Complete(d, a, 123));
        Assert.False(ClubNoticeRules.Reserve(d, a, Now));
        Assert.True(ClubNoticeRules.Reserve(d, r, Now));
        Assert.True(ClubNoticeRules.Complete(d, r, 124));
        Assert.False(ClubNoticeRules.Reserve(d, r, Now));
        Assert.Equal(2, d.Integrations.Cards.Count);
    }

    [Fact]
    public void ChangedChannelReadingOrMeetingBlocksNewPublication()
    {
        var d = Data();
        var a = Notice(ClubNoticeKind.Announcement);
        d.Integrations.Club = new(MeetingAnnouncements: true);
        d.Integrations.Set(IntegrationSlot.ClubAnnouncements, 11);
        Assert.False(ClubNoticeRules.Reserve(d, a, Now));
        d.Integrations.Set(IntegrationSlot.ClubAnnouncements, 10);
        d.Meeting = d.Meeting! with
        {
            Start = Start.AddHours(1)
        };
        Assert.False(ClubNoticeRules.Reserve(d, a, Now));
        d.Meeting = new(99, 1, Start);
        d.CurrentClubBook = new(2, 20, "Other", "Author");
        Assert.False(ClubNoticeRules.Reserve(d, a, Now));
    }

    [Fact]
    public void RecoveryRequiresMatchingMarkerAndCanFinishAfterDisable()
    {
        var d = Data();
        var a = Notice(ClubNoticeKind.Announcement);
        d.Integrations.Club = new(MeetingAnnouncements: true);
        d.Integrations.Set(IntegrationSlot.ClubAnnouncements, 10);
        Assert.True(ClubNoticeRules.Reserve(d, a, Now));
        d.Integrations.Club = new();
        Assert.True(ClubNoticeRules.IsOwned(a, 50, 50, new[] { a.Marker }));
        Assert.False(ClubNoticeRules.IsOwned(a, 50, 51, new[] { a.Marker }));
        Assert.False(ClubNoticeRules.IsOwned(a, 50, 50, new[] { "wrong" }));
        Assert.True(ClubNoticeRules.Complete(d, a, 123));
        Assert.Null(d.Integrations.PendingClubNotice);
    }
}
