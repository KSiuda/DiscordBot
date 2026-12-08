using OazaBot.Infrastructure;
using Xunit;

public sealed class CommunityDiscoveryTests
{
    [Fact]
    public void DefaultsKeepOldHomeAndPlacesOff()
    {
        var s = new ServerIntegrations();
        s.Set(IntegrationSlot.BuddyRead, 10);
        Assert.False(s.Club.CommunityDiscoveryHome);
        Assert.False(s.Club.CommunityPlaceLinks);
        Assert.Empty(CommunityDiscoveryRules.Places(s, true, (_, _) => true));
        s.Club = s.Club.Set(ClubOption.CommunityDiscoveryHome, "1");
        Assert.Empty(CommunityDiscoveryRules.Places(s, true, (_, _) => true));
        s.Club = s.Club.Set(ClubOption.CommunityPlaceLinks, "1").Set(ClubOption.CommunityDiscoveryHome, "0");
        Assert.Single(CommunityDiscoveryRules.Places(s, true, (_, _) => true));
    }
    [Fact]
    public void PlacesCheckVisibilityClubAccessAndDeduplicate()
    {
        var s = new ServerIntegrations();
        s.Club = new(CommunityPlaceLinks: true);
        s.Set(IntegrationSlot.BuddyRead, 10);
        s.Set(IntegrationSlot.Reviews, 11);
        s.Set(IntegrationSlot.Tbr, 10);
        s.Set(IntegrationSlot.ClubDiscussion, 12);
        s.Set(IntegrationSlot.ClubArchive, 13);
        Assert.Equal(new ulong[] { 10 }, CommunityDiscoveryRules.Places(s, false, (_, id) => id != 11).Select(x => x.ChannelId));
        Assert.Equal(new ulong[] { 10, 12, 13 }, CommunityDiscoveryRules.Places(s, true, (_, id) => id != 11).Select(x => x.ChannelId));
        Assert.Empty(CommunityDiscoveryRules.Places(s, true, (_, _) => false));
    }
    [Fact]
    public void DashboardRequiresExistingModuleAccessAndIndependentShelfOptIn()
    {
        var book = new Proposal(1, 10, "Book", "Author");
        Assert.False(CommunityDiscoveryRules.ShowClub(false, book));
        Assert.False(CommunityDiscoveryRules.ShowClub(true, null));
        Assert.True(CommunityDiscoveryRules.ShowClub(true, book));
        Assert.False(CommunityDiscoveryRules.ShowShelf(new(), true));
        Assert.False(CommunityDiscoveryRules.ShowShelf(new(ShelfDiscussionDiscovery: true), false));
        Assert.True(CommunityDiscoveryRules.ShowShelf(new(ShelfDiscussionDiscovery: true), true));
        Assert.Null(FeatureAccessService.SocialAction(["tools"]));
        Assert.Null(FeatureAccessService.SocialAction(["places"]));
        Assert.Equal(Feature.Library, FeatureAccessService.PanelAccess("panel:123:ux:discussions.planowana.0").Feature);
    }
}
