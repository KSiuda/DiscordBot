using Discord;
using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.BookClub;
using OazaBot.Features.BookClub.Publication;

public sealed class ClubEventRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Start = Now.AddDays(10);
    private static CommunityData Data() => new() { CurrentClubBook = new(1, 10, "Book", "Author") };
    private static ClubEventReservation Pending(ulong channel = 0) => new("token", 1, 1, channel, Start, Start.AddHours(1));

    [Fact]
    public void VoiceRequiresExplicitOptInAndMappedChannel()
    {
        var d = Data();
        var p = Pending(10);
        d.Integrations.Set(IntegrationSlot.ClubVoice, 10);
        Assert.False(ClubEventRules.Reserve(d, p));
        d.Integrations.Club = new(NativeVoiceEvent: true);
        Assert.False(ClubEventRules.Reserve(d, p with
        {
            ChannelId = 11
        }));
        Assert.True(ClubEventRules.Reserve(d, p));
        Assert.False(ClubEventRules.Reserve(d, p));
        Assert.False(ClubEventRules.Reserve(d, Pending()));
        var snapshot = d.Snapshot();
        Assert.Equal(p, snapshot.Integrations.PendingClubEvent);
        Assert.True(ClubEventRules.Complete(d, p, 100));
        Assert.Equal(100UL, d.Meeting!.EventId);
        Assert.Null(d.Integrations.PendingClubEvent);
        Assert.False(ClubEventRules.Reserve(d, p));
        Assert.False(ClubEventRules.Complete(d, p, 101));
    }

    [Fact]
    public void LegacyExternalEventsWorkWithoutVoiceOptInAndCanBeRecoveredAfterDisable()
    {
        var d = Data();
        var p = Pending();
        Assert.True(ClubEventRules.Reserve(d, p));
        d.Integrations.Club = new(NativeVoiceEvent: false, MeetingPoll: false);
        Assert.True(ClubEventRules.Complete(d, p, 123));
        Assert.Equal(Start, d.Meeting!.Start);
    }

    [Fact]
    public void PollDateIsOptionalButAuthoritativeWhenEnabled()
    {
        var d = Data();
        Assert.Equal(Start, ClubEventRules.ResolveStart(d, "2026-12-15 12:00", TimeZoneInfo.Utc, Now));
        Assert.Throws<ArgumentException>(() => ClubEventRules.ResolveStart(d, "", TimeZoneInfo.Utc, Now));
        d.Integrations.Club = new(MeetingPoll: true);
        var poll = ClubMeetingPollRules.Create(d, "2026-12-15 12:00\n2026-12-16 12:00", TimeZoneInfo.Utc, Now);
        Assert.Throws<ArgumentException>(() => ClubEventRules.ResolveStart(d, "2026-12-15 12:00", TimeZoneInfo.Utc, Now));
        Assert.False(ClubEventRules.Reserve(d, Pending()));
        ClubMeetingPollRules.Select(d, poll.Id, 0, Now);
        Assert.Equal(Start, ClubEventRules.ResolveStart(d, "", TimeZoneInfo.Utc, Now));
        Assert.Throws<ArgumentException>(() => ClubEventRules.ResolveStart(d, "2026-12-16 12:00", TimeZoneInfo.Utc, Now));
        Assert.True(ClubEventRules.Reserve(d, Pending()));
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Create(d, "2026-12-17 12:00\n2026-12-18 12:00", TimeZoneInfo.Utc, Now));
        Assert.Throws<ArgumentException>(() => ClubLifecycle.SelectBook(d, 2));
    }

    [Fact]
    public void RecoveryRejectsWrongCreatorGuildChannelTypeDateOrMarker()
    {
        var p = Pending(10);
        Assert.True(ClubEventRules.Matches(p, 50, 50, 1, 10, GuildScheduledEventType.Voice, Start, p.Marker));
        Assert.False(ClubEventRules.Matches(p, 50, 51, 1, 10, GuildScheduledEventType.Voice, Start, p.Marker));
        Assert.False(ClubEventRules.Matches(p, 50, 50, 2, 10, GuildScheduledEventType.Voice, Start, p.Marker));
        Assert.False(ClubEventRules.Matches(p, 50, 50, 1, 11, GuildScheduledEventType.Voice, Start, p.Marker));
        Assert.False(ClubEventRules.Matches(p, 50, 50, 1, 10, GuildScheduledEventType.External, Start, p.Marker));
        Assert.False(ClubEventRules.Matches(p, 50, 50, 1, 10, GuildScheduledEventType.Voice, Start.AddMinutes(1), p.Marker));
        Assert.False(ClubEventRules.Matches(p, 50, 50, 1, 10, GuildScheduledEventType.Voice, Start, "wrong"));
    }

    [Theory]
    [InlineData("wydarzenie-glosowe", false)]
    [InlineData("odzyskaj-wydarzenie", true)]
    [InlineData("zwolnij-wydarzenie", true)]
    [InlineData("odlacz-wydarzenie", true)]
    public void OnlyConfiguredVoiceOperationIsDelegated(string action, bool adminOnly)
        => Assert.Equal(adminOnly, FeatureAccessService.ClubActionRequiresServerAdmin(action));
}
