using OazaBot.Features.LiteraryContests;
using OazaBot.Infrastructure;
using Xunit;

public sealed class ContestWatchRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);

    private static LiteraryContest Entry(string id, DateOnly deadline, DateOnly? start = null, string category = "Proza") =>
        new(id, id, deadline, category, "", "", "https://example.org/", "", start);

    [Fact]
    public void BaselineOnlyIncludesOpenMatchingContestsAndDeduplicatesIds()
    {
        var entries = new[]
        {
            Entry("open", Today),
            Entry("open", Today.AddDays(1)),
            Entry("future", Today.AddDays(5), Today.AddDays(1)),
            Entry("expired", Today.AddDays(-1)),
            Entry("poetry", Today, category: "Poezja")
        };

        Assert.Equal(new[] { "open" }, ContestWatchRules.Baseline(entries, "proza", Today));
        Assert.Equal(new[] { "open", "poetry" }, ContestWatchRules.Baseline(entries, "all", Today));
        Assert.Equal(new[] { "open", "future" }, ContestWatchRules.Baseline(entries, "Proza", Today.AddDays(1)));
    }

    [Fact]
    public void FreshEntriesExcludeSeenAndLimitEachPublication()
    {
        var entries = Enumerable.Range(0, 15).Select(n => Entry("entry-" + n, Today.AddDays(2))).ToArray();
        var watch = new ContestWatch(42, "all", ["entry-0", "entry-1"], "revision");
        var fresh = ContestWatchRules.Fresh(entries, watch, Today);

        Assert.Equal(8, fresh.Length);
        Assert.Equal("entry-2", fresh[0].Id);
        Assert.Equal("entry-9", fresh[^1].Id);
    }

    [Fact]
    public void SeenUpdatePreservesCurrentRevisionAndBoundsHistory()
    {
        var data = new SocialData
        {
            ContestWatch = new ContestWatch(42, "all", Enumerable.Range(0, 10000).Select(n => "old-" + n).ToArray(), "current")
        };
        var original = data.ContestWatch;
        var entries = new[] { Entry("new", Today), Entry("new", Today), Entry("old-9999", Today) };

        Assert.False(ContestWatchRules.MarkSeen(data, "obsolete", entries));
        Assert.Same(original, data.ContestWatch);
        Assert.True(ContestWatchRules.MarkSeen(data, "current", entries));
        Assert.Equal(10000, data.ContestWatch!.Seen.Length);
        Assert.Equal("old-1", data.ContestWatch.Seen[0]);
        Assert.Equal("new", data.ContestWatch.Seen[^1]);
        Assert.Equal("current", data.ContestWatch.Revision);
        Assert.Equal(42UL, data.ContestWatch.Channel);
    }
}
