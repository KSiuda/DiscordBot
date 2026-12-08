using OazaBot.DiscordTransport.Components;
using OazaBot.Infrastructure;
using OazaBot.Infrastructure.Persistence;
using Xunit;
using Discord;
using OazaBot.Features.NextRead;

public sealed class ReleaseUxTests
{
    [Theory]
    [InlineData("tbr", true)]
    [InlineData("reroll.1", true)]
    [InlineData("startbook.2", true)]
    [InlineData("pick.bingo.1.0.0", true)]
    [InlineData("pickbook.buddy.0.0", true)]
    [InlineData("privacy.library.1", true)]
    [InlineData("privacy.library.0", false)]
    [InlineData("buddy", false)]
    [InlineData("board.1", false)]
    public void LibraryDependencyDoesNotBlockIndependentViewsOrRevocation(string route, bool expected)
        => Assert.Equal(expected, ReleaseAccessRules.RequiresLibrary(route.Split('.')));
    [Fact]
    public void PollPartitionChangesOnlyWhenPollValuesChange()
    {
        var d = new SocialData();
        var p = new NextReadPoll(1, 1, 10, DateTimeOffset.UtcNow, [new(1, "Book", "Author"), new(2, "Other", "Author")], new() { { 2, 1 }, { 3, 2 } });
        d.NextReadPolls.Add(p);
        var next = d.Snapshot();
        next.NextReadPolls[0].Votes.Clear();
        next.NextReadPolls[0].Votes[3] = 2;
        next.NextReadPolls[0].Votes[2] = 1;
        Assert.Empty(SocialPartitions.Changed(d, next));
        next.Profiles[1] = new(ShareStats: true);
        Assert.Equal("profiles", Assert.Single(SocialPartitions.Changed(d, next)).Key);
        next.NextReadPolls[0].Votes[2] = 2;
        Assert.Contains("nextread", SocialPartitions.Changed(d, next).Keys);
        next = d.Snapshot();
        next.NextReadPolls[0] = next.NextReadPolls[0] with
        {
            Closed = true
        };
        Assert.Equal("nextread", Assert.Single(SocialPartitions.Changed(d, next)).Key);
    }
    [Fact]
    public void MaximumJournalControlIdFitsDiscord()
    {
        var id = $"social:{ulong.MaxValue}:jpub.book.{int.MaxValue}.{ulong.MaxValue}.{new string('A', 24)}";
        Assert.InRange(id.Length, 1, 100);
        var b = PanelRows.Create().WithButton("Opublikuj wpis", id, row: 0);
        Assert.Single(PanelRows.Build(b).Components);
    }
}
