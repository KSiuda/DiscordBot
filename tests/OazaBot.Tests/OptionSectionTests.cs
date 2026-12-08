using OazaBot.Infrastructure;
using Xunit;

public sealed class OptionSectionTests
{
    [Fact]
    public void EveryOptionHasExactlyOneCategoryAndFitsDiscordLimits()
    {
        var all = OptionSections.All.SelectMany(s => s.Options).ToArray();
        Assert.Equal(ClubOptions.Definitions.Count, all.Length);
        Assert.Equal(all.Length, all.Distinct().Count());
        Assert.Equal(Enum.GetValues<ClubOption>().Order(), all.Order());
        foreach (var section in OptionSections.All)
        {
            Assert.InRange(section.Options.Length, 1, 25);
            Assert.All(section.Options, option => Assert.Equal(section.Route, OptionSections.RouteFor(option)));
        }
    }
    [Theory]
    [InlineData("optclub")]
    [InlineData("optmeeting")]
    [InlineData("optarchive")]
    [InlineData("optbooks")]
    [InlineData("optsocial")]
    public void OptionCategoryRoutesAreAdminOnly(string route)
    {
        foreach (var kind in new[] { "nav", "action" })
        {
            var access = FeatureAccessService.PanelAccess($"panel:123:{kind}:{route}");
            Assert.True(access.Known);
            Assert.True(access.AdminOnly);
            Assert.False(FeatureAccessService.Authorize(new FeaturePolicy(), access, Array.Empty<ulong>(), false).Allowed);
        }
    }
    [Fact]
    public void CategoryCannotSubmitUnrelatedOptionsAndOldAdminControlsStillWork()
    {
        Assert.True(OptionSections.Allows("optbooks", ClubOption.ThreadBookCards));
        Assert.False(OptionSections.Allows("optbooks", ClubOption.ReadingTrends));
        Assert.False(OptionSections.Allows("unknown", ClubOption.ReadingTrends));
        Assert.True(OptionSections.Allows("cluboptions", ClubOption.ReadingTrends));
        Assert.Null(FeatureAccessService.SocialAction(["writers"]));
        Assert.Null(FeatureAccessService.SocialAction(["activities"]));
        Assert.Equal(Feature.LiteraryContests, FeatureAccessService.SocialAction(["contest"]));
    }
}
