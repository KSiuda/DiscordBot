using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.BookClub;
using OazaBot.Features.BookClub.Publication;

public sealed class ClubMeetingPollTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
    private static CommunityData Data() => new() { CurrentClubBook = new(1, 10, "Selected", "Author"), Integrations = new() { Club = new(MeetingPoll: true) } };
    private static ClubMeetingPoll Open(CommunityData d) => ClubMeetingPollRules.Create(d, "2026-12-19 18:00\n2026-12-20 18:00\n2026-12-21 19:00", Zone, Now);

    [Fact]
    public void MultiChoiceReplacesPreviousVoteAndCanBeWithdrawn()
    {
        var d = Data();
        var p = Open(d);
        ClubMeetingPollRules.Vote(d, p.Id, 20, [0, 2], Now);
        ClubMeetingPollRules.Vote(d, p.Id, 30, [0, 1], Now);
        Assert.Equal(new[] { 2, 1, 1 }, p.Counts());
        ClubMeetingPollRules.Vote(d, p.Id, 20, [1], Now);
        Assert.Equal(new[] { 1, 2, 0 }, p.Counts());
        ClubMeetingPollRules.Vote(d, p.Id, 20, [], Now);
        Assert.Equal(new[] { 1, 1, 0 }, p.Counts());
        Assert.Null(ClubMeetingPollRules.OwnAvailability(d, 20));
    }

    [Fact]
    public void CloseRetainsAggregatesButErasesIndividualVotes()
    {
        var d = Data();
        var p = Open(d);
        ClubMeetingPollRules.Vote(d, p.Id, 20, [0, 2], Now);
        ClubMeetingPollRules.Vote(d, p.Id, 30, [0, 1], Now);
        var selected = ClubMeetingPollRules.Select(d, p.Id, 1, Now);
        Assert.Equal(p.Options[1], selected);
        Assert.False(d.MeetingPoll!.Open);
        Assert.Empty(d.MeetingPoll.Votes);
        Assert.Equal(new[] { 2, 1, 1 }, d.MeetingPoll.Counts());
        Assert.Equal(selected, ClubCardRules.Content(d)!.Meeting);
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Vote(d, p.Id, 20, [1], Now));
        Assert.Null(ClubMeetingPollRules.OwnAvailability(d, 20));
    }

    [Fact]
    public void InvalidDatesAndStaleOrForgedVotesFail()
    {
        var d = Data();
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Create(d, "2026-12-01 18:00\n2026-12-20 18:00", Zone, Now));
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Create(d, "2026-12-19 18:00\n2026-12-19 18:00", Zone, Now));
        var p = Open(d);
        Assert.Throws<ArgumentException>(() => Open(d));
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Vote(d, p.Id, 20, [0, 0], Now));
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Vote(d, p.Id, 20, [10], Now));
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Vote(d, p.Id, 20, [0], p.Options[0]));
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Vote(d, "wrong", 20, [0], Now));
        ClubMeetingPollRules.Cancel(d, p.Id);
        var next = Open(d);
        Assert.NotEqual(p.Id, next.Id);
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Select(d, p.Id, 1, Now));
        d.CurrentClubBook = new(2, 30, "Other", "Author");
        Assert.Null(ClubMeetingPollRules.Current(d));
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Vote(d, next.Id, 20, [0], Now));
    }

    [Fact]
    public void PrivacyErasureAndSnapshotIsolation()
    {
        var d = Data();
        var p = Open(d);
        ClubMeetingPollRules.Vote(d, p.Id, 20, [0, 1], Now);
        ClubMeetingPollRules.Vote(d, p.Id, 30, [2], Now);
        var snapshot = d.Snapshot();
        snapshot.MeetingPoll!.Votes[20][0] = 2;
        Assert.Equal(new[] { 0, 1 }, d.MeetingPoll!.Votes[20]);
        Assert.Equal(new[] { p.Options[0], p.Options[1] }, ClubMeetingPollRules.OwnAvailability(d, 20));
        var export = System.Text.Json.JsonSerializer.Serialize(PrivacyFeature.SelectOwn(d, 20));
        Assert.Contains("MeetingAvailability", export);
        PersonalDataRules.Erase(d, 20, PersonalDataCategories.Club);
        Assert.Null(ClubMeetingPollRules.OwnAvailability(d, 20));
        Assert.Single(p.Votes);
        Assert.Equal(new[] { 0, 0, 1 }, p.Counts());
    }

    [Theory]
    [InlineData("candidate.round.0", false)]
    [InlineData("candidatevote.round.1.0", false)]
    [InlineData("meetingvote.poll.0", false)]
    [InlineData("meetingclear.poll.0", false)]
    [InlineData("meetingchoose.poll", true)]
    [InlineData("meetingcancel.poll", true)]
    [InlineData("meetingcancelok.poll", true)]
    public void RoutesRemainClubScoped(string route, bool admin)
    {
        var op = FeatureAccessService.PanelAccess("panel:123:ux:" + route);
        Assert.True(op.Known);
        Assert.Equal(Feature.BookClub, op.Feature);
        Assert.Equal(admin, op.AdminOnly);
    }
}
