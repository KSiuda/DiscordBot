using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.Challenges;

public sealed class ChallengeV2Tests
{
    private static readonly DateOnly Today = new(2026, 12, 5);
    [Fact]
    public void AdvancedCreationRequiresOptInAndValidCriteria()
    {
        var d = new CommunityData();
        var end = Today.AddDays(9);
        Assert.Throws<ArgumentException>(() => ChallengeV2Rules.Create(d, 1, "Goal", false, "authors", 2, Today, end, Today));
        d.Integrations.Club = d.Integrations.Club.Set(ClubOption.AdvancedChallenges, "1");
        Assert.Throws<ArgumentException>(() => ChallengeV2Rules.Create(d, 1, "Goal", true, "authors", 2, Today, end, Today));
        Assert.Throws<ArgumentException>(() => ChallengeV2Rules.Create(d, 1, "Goal", false, "days", 11, Today, end, Today));
        var id = ChallengeV2Rules.Create(d, 1, "Goal", false, "authors", 2, Today, end, Today);
        var c = SocialRules.Challenge(d.Social, id, 1);
        Assert.Equal(ChallengeMetric.Authors, c.Metric);
        Assert.Equal(c, d.Snapshot().Social.Challenges.Single());
        Assert.Equal("optevents", OptionSections.RouteFor(ClubOption.AdvancedChallenges));
    }
    [Fact]
    public void PeriodValidationAndFiltersPreservePrivateChallenges()
    {
        Assert.True(ChallengeV2Rules.TryPeriod("2026-12-01 / 2026-12-31", Today, out _, out _));
        Assert.False(ChallengeV2Rules.TryPeriod("2026-12-01 / 2026-12-04", Today, out _, out _));
        Assert.False(ChallengeV2Rules.TryPeriod("2026-12-01 / 2028-01-01", Today, out _, out _));
        ReadingChallenge[] entries = [new(1, 1, "Own", false, false, 10, Today, Today.AddDays(5)), new(2, 2, "Private", false, false, 10, Today, Today.AddDays(5)), new(3, 2, "Group", true, false, 10, Today.AddDays(1), Today.AddDays(5))];
        Assert.Equal(new[] { 1 }, ChallengeV2Rules.Filter(entries, 1, "active", Today).Select(x => x.Id));
        Assert.Equal(new[] { 3 }, ChallengeV2Rules.Filter(entries, 1, "upcoming", Today).Select(x => x.Id));
        Assert.Equal(new[] { 3, 1 }, ChallengeV2Rules.Filter(entries, 1, "all", Today).Select(x => x.Id));
    }
    [Fact]
    public void PersonalProgressCountsDistinctAuthorsAndCompletionDatesOnlyWithinPeriod()
    {
        var c = new ReadingChallenge(1, 1, "Goal", false, false, 5, Today.AddDays(-4), Today.AddDays(5), Metric: ChallengeMetric.Authors);
        Book Make(int id, ulong owner, string author, int day, string status = "przeczytana") => new(id, owner, "Title " + id, author, 100, new DateTimeOffset(2026, 12, day, 12, 0, 0, TimeSpan.Zero), status);
        Book[] books = [Make(1, 1, "Author", 1), Make(2, 1, "author", 1), Make(3, 1, "Other", 2), Make(4, 2, "Private", 3), Make(5, 1, "Future", 7), Make(6, 1, "Unfinished", 3, "czytana")];
        Assert.Equal(2L, ChallengeV2Rules.PersonalProgress(c, 1, books, Today));
        Assert.Equal(2L, ChallengeV2Rules.PersonalProgress(c with
        {
            Metric = ChallengeMetric.CompletionDays
        }, 1, books, Today));
        Assert.Equal(3L, ChallengeV2Rules.PersonalProgress(c with
        {
            Metric = null
        }, 1, books, Today));
        Assert.Equal(0L, ChallengeV2Rules.PersonalProgress(c with
        {
            Closed = true,
            ClosedOn = Today.AddDays(-5)
        }, 1, books, Today));
        Assert.Throws<ArgumentException>(() => ChallengeV2Rules.PersonalProgress(c, 2, books, Today));
    }
    [Fact]
    public void RoutesRequireChallengeAccess()
    {
        Assert.Equal(Feature.Challenges, FeatureAccessService.SocialAction(["challengeadvanced"]));
        Assert.Equal(Feature.Challenges, FeatureAccessService.SocialAction(["challengefilterpage", "active", "0"]));
    }
}
