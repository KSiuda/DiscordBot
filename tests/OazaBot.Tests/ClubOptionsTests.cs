using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.BookClub;
using OazaBot.Features.BookClub.Publication;

public sealed class ClubOptionsTests
{
    [Fact]
    public void DefaultsKeepLegacyRulesAndNewAutomationOff()
    {
        var s = new ClubOptions();
        Assert.False(s.CandidateCards);
        Assert.False(s.MeetingPoll);
        Assert.False(s.MonthlyCard);
        Assert.False(s.AutoRefreshCard);
        Assert.False(s.WinnerCooldown);
        Assert.False(s.LinkedDiscovery);
        Assert.False(s.NativeVoiceEvent);
        Assert.True(s.ClubDm);
        Assert.Equal(5, s.ProposalLimit);
        Assert.False(s.CanPublish(false));
        Assert.False(s.CanPublish(true));
        s = s.Set(ClubOption.AutoRefreshCard, "1");
        Assert.False(s.CanPublish(true));
        s = s.Set(ClubOption.MonthlyCard, "1");
        Assert.True(s.CanPublish(true));
        s = s.Set(ClubOption.AutoRefreshCard, "0");
        Assert.True(s.CanPublish(false));
        Assert.False(s.CanPublish(true));
        Assert.False(ClubOptions.TryOption("999", out _));
        Assert.False(ClubOptions.TryOption("1", out _));
        Assert.Throws<ArgumentException>(() => s.Set(ClubOption.ProposalLimit, "31"));
        Assert.Throws<ArgumentException>(() => s.Set(ClubOption.MeetingPoll, "yes"));
    }
    [Fact]
    public void DisablingPollPreservesVotesButBlocksOldControls()
    {
        var now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        var d = new CommunityData { CurrentClubBook = new(1, 10, "Book", "Author") };
        var dates = "2026-12-19 18:00\n2026-12-20 18:00";
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Create(d, dates, TimeZoneInfo.Utc, now));
        d.Integrations.Club = new(MeetingPoll: true);
        var p = ClubMeetingPollRules.Create(d, dates, TimeZoneInfo.Utc, now);
        ClubMeetingPollRules.Vote(d, p.Id, 20, [0], now);
        d.Integrations.Club = d.Integrations.Club.Set(ClubOption.MeetingPoll, "0");
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Vote(d, p.Id, 20, [1], now));
        Assert.Throws<ArgumentException>(() => ClubMeetingPollRules.Select(d, p.Id, 0, now));
        Assert.Equal(new[] { 0 }, p.Votes[20]);
        Assert.NotNull(ClubMeetingPollRules.OwnAvailability(d, 20));
        Assert.False(ClubCardRules.Content(d)!.AvailabilityOpen);
        PersonalDataRules.Erase(d, 20, PersonalDataCategories.Club);
        Assert.Empty(p.Votes);
        d.Integrations.Club = d.Integrations.Club.Set(ClubOption.MeetingPoll, "1");
        ClubMeetingPollRules.Vote(d, p.Id, 30, [1], now);
        Assert.Equal(new[] { 0, 1 }, p.Counts());
    }
    [Fact]
    public void ProposalLimitAndCooldownAreIndependent()
    {
        var d = new CommunityData { CurrentClubBook = new(1, 10, "Previous", "Author"), Phase = ClubPhase.Collecting };
        ClubLifecycle.RequireProposal(d, 10, "New", "Author");
        d.Proposals.Add(new(2, 10, "New", "Author"));
        ClubLifecycle.RequireProposal(d, 10, "Other", "Author");
        d.Integrations.Club = new(ProposalLimit: 1);
        Assert.Throws<ArgumentException>(() => ClubLifecycle.RequireProposal(d, 10, "Other", "Author"));
        d.Integrations.Club = new(ProposalLimit: 0);
        ClubLifecycle.RequireProposal(d, 10, "Other", "Author");
        d.Integrations.Club = new(ProposalLimit: 0, WinnerCooldown: true);
        Assert.Throws<ArgumentException>(() => ClubLifecycle.RequireProposal(d, 10, "Other", "Author"));
    }
    [Theory]
    [InlineData("nav:cluboptions")]
    [InlineData("action:cluboptions")]
    [InlineData("modal:cluboptions.MonthlyCard")]
    public void OnlyServerAdministratorsCanChangeSettings(string route)
    {
        var op = FeatureAccessService.PanelAccess("panel:123:" + route);
        Assert.True(op.Known);
        Assert.True(op.AdminOnly);
        Assert.Null(op.Feature);
        var p = new FeaturePolicy();
        p.Set(Feature.BookClub, AccessMode.Roles, new ulong[] { 10 });
        Assert.False(FeatureAccessService.Authorize(p, op, new ulong[] { 10, 20 }, false, 20).Allowed);
        Assert.True(FeatureAccessService.Authorize(p, op, Array.Empty<ulong>(), true).Allowed);
    }
}
