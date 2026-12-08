using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.BookClub;
using OazaBot.Features.BookClub.Publication;

public sealed class ClubV2RulesTests
{
    [Fact]
    public void OneProposalPerMemberAndPreviousWinnerCooldown()
    {
        var d = new CommunityData { CurrentClubBook = new(1, 10, "Previous", "Author"), Phase = ClubPhase.Collecting };
        d.Integrations.Club = new(WinnerCooldown: true, ProposalLimit: 1);
        Assert.Throws<ArgumentException>(() => ClubLifecycle.RequireProposal(d, 10, "New", "Author"));
        ClubLifecycle.RequireProposal(d, 20, "First", "Author");
        d.Proposals.Add(new(2, 20, "First", "Author"));
        Assert.Throws<ArgumentException>(() => ClubLifecycle.RequireProposal(d, 20, "Other", "Author"));
        Assert.Throws<ArgumentException>(() => ClubLifecycle.RequireProposal(d, 30, " FIRST ", "author"));
        Assert.True(ClubLifecycle.RemoveProposal(d, 2, 20, false));
        ClubLifecycle.RequireProposal(d, 20, "Other", "Author");
        d.CurrentClubBook = d.CurrentClubBook with
        {
            Owner = 0
        };
        ClubLifecycle.RequireProposal(d, 10, "New", "Author");
        d.Phase = ClubPhase.Voting;
        d.VotingOpen = true;
        Assert.Throws<ArgumentException>(() => ClubLifecycle.RequireProposal(d, 30, "Other", "Author"));
    }

    [Fact]
    public void PublicationReservationSurvivesSnapshotAndRejectsDuplicateSends()
    {
        var s = new ServerIntegrations();
        s.Set(IntegrationSlot.ClubCurrentBook, 10);
        Assert.True(ClubCardRules.Reserve(s, 1, 10, null));
        s = s.Snapshot();
        Assert.Equal(10UL, s.PendingClubCardChannel);
        Assert.False(ClubCardRules.Reserve(s, 1, 10, null));
        Assert.False(ClubCardRules.Complete(s, 1, 11, 100, null));
        Assert.True(ClubCardRules.Complete(s, 1, 10, 100, null));
        Assert.Equal(0UL, s.PendingClubCardChannel);
        var r = Assert.IsType<PublishedCardRef>(ClubCardRules.Current(s));
        Assert.Equal(100UL, r.MessageId);
        Assert.False(ClubCardRules.Reserve(s, 1, 10, null));
        Assert.True(ClubCardRules.Reserve(s, 1, 10, r));
        s.Set(IntegrationSlot.ClubCurrentBook, 11);
        Assert.False(ClubCardRules.Complete(s, 1, 10, 101, r));
        Assert.Equal(10UL, s.PendingClubCardChannel);
        Assert.Equal(r, ClubCardRules.Current(s));
    }

    [Fact]
    public void CardOwnershipRequiresBothBotAuthorAndGuildMarker()
    {
        Assert.True(ClubCardRules.IsOwned(10, 10, new[] { ClubCardRules.Marker(1) }, 1));
        Assert.False(ClubCardRules.IsOwned(10, 20, new[] { ClubCardRules.Marker(1) }, 1));
        Assert.False(ClubCardRules.IsOwned(10, 10, new[] { ClubCardRules.Marker(2) }, 1));
        Assert.False(ClubCardRules.IsOwned(10, 10, new string?[] { null }, 1));
    }

    [Fact]
    public void CurrentCardUsesOnlySelectedBookAndMatchingMeeting()
    {
        var d = new CommunityData { CurrentClubBook = new(1, 10, "Selected", "Author"), Meeting = new(12, 2, DateTimeOffset.UtcNow) };
        var content = Assert.IsType<ClubCardContent>(ClubCardRules.Content(d));
        Assert.Null(content.Meeting);
        Assert.Equal(0UL, content.EventId);
        d.Meeting = d.Meeting with
        {
            BookId = 1
        };
        var linked = Assert.IsType<ClubCardContent>(ClubCardRules.Content(d));
        Assert.Equal(12UL, linked.EventId);
        var e = ClubCardRules.Render(1, linked);
        Assert.Equal("Selected", e.Title);
        Assert.Equal(ClubCardRules.Marker(1), e.Footer?.Text);
        Assert.Contains("Spotkanie klubowe", e.Fields.Select(x => x.Name));
    }
}
