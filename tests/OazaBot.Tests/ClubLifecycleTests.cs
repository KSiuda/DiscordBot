using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.BookClub;

public sealed class ClubLifecycleTests
{
    private static CommunityData Data() => new() { Proposals = [new(1, 10, "A", "Autor A"), new(2, 20, "B", "Autor B")], NextId = 3 };
    [Fact]
    public void RoundFreezesUntilExplicitNewRoundAndKeepsHistory()
    {
        var d = Data();
        Assert.Equal(ClubPhase.Collecting, ClubLifecycle.Phase(d));
        ClubLifecycle.Open(d, "Grudzień", null);
        Assert.Throws<ArgumentException>(() => ClubLifecycle.RemoveProposal(d, 1, 10, true));
        Assert.Throws<ArgumentException>(() => ClubLifecycle.NewRound(d));
        Assert.True(CommunityRules.Vote(d, 10, 1));
        Assert.True(CommunityRules.CloseVoting(d, DateTimeOffset.UtcNow));
        Assert.Equal(ClubPhase.Results, ClubLifecycle.Phase(d.Snapshot()));
        Assert.Throws<ArgumentException>(() => ClubLifecycle.Open(d, "Ponownie", null));
        Assert.Throws<ArgumentException>(() => ClubLifecycle.RequireCollecting(d));
        ClubLifecycle.SelectBook(d, 1);
        Assert.Equal(ClubPhase.Reading, ClubLifecycle.Phase(d.Snapshot()));
        ClubLifecycle.NewRound(d);
        Assert.Equal(ClubPhase.Collecting, ClubLifecycle.Phase(d.Snapshot()));
        Assert.Empty(d.Proposals);
        Assert.Empty(d.Votes);
        Assert.Single(d.ClubHistory);
        Assert.Equal(1, d.CurrentClubBook!.Id);
    }
    [Fact]
    public void LegacyZeroVoteArchiveIsNotCollecting()
    {
        var d = Data();
        d.ClubHistory.Add(new("Old", DateTimeOffset.UtcNow, d.Proposals.ToList(), new()));
        Assert.Equal(ClubPhase.Results, ClubLifecycle.Phase(d));
        d.CurrentClubBook = d.Proposals[0];
        Assert.Equal(ClubPhase.Reading, ClubLifecycle.Phase(d));
        ClubLifecycle.NewRound(d);
        Assert.Equal(ClubPhase.Collecting, ClubLifecycle.Phase(d));
    }
    [Fact]
    public void OnlyOwnerOrModeratorCanRemoveDuringCollection()
    {
        var d = Data();
        Assert.False(ClubLifecycle.RemoveProposal(d, 1, 20, false));
        Assert.True(ClubLifecycle.RemoveProposal(d, 1, 20, true));
        Assert.True(ClubLifecycle.RemoveProposal(d, 2, 20, false));
    }
    [Fact]
    public void StaleRoundConfirmationCannotChangeNewRound()
    {
        var d = Data();
        var old = d.RoundId;
        ClubLifecycle.NewRound(d);
        Assert.Throws<ArgumentException>(() => ClubLifecycle.CheckRound(d, old));
    }
}
