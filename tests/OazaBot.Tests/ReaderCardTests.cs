using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.ReaderProfiles;

public sealed class ReaderCardTests
{
    [Fact]
    public void DirectoryRequiresSeparateConsentAndRevokesWithProfile()
    {
        var d = new SocialData();
        SocialRules.SetProfile(d, 1, new(true, true, true, "bio"));
        Assert.False(ReaderCardRules.Listed(SocialRules.Profile(d, 1)));
        SocialRules.SetProfile(d, 1, SocialRules.Profile(d, 1) with
        {
            ListInDirectory = true
        });
        Assert.True(ReaderCardRules.Listed(SocialRules.Profile(d, 1)));
        SocialRules.SetProfile(d, 1, SocialRules.Profile(d, 1) with
        {
            ShareProfile = false
        });
        var p = SocialRules.Profile(d, 1);
        Assert.False(p.ListInDirectory);
        Assert.False(p.ShareLibrary);
        Assert.True(p.ShareStats);
    }
    [Fact]
    public void DirectoryOnlyListsAvailableExplicitlyConsentedOtherReaders()
    {
        var d = new SocialData();
        foreach (ulong id in new ulong[] { 1, 2, 3, 4 })
            SocialRules.SetProfile(d, id, new(ShareProfile: true, ListInDirectory: id != 3));
        Assert.Empty(ReaderCardRules.Directory(new(), d, 1, _ => true));
        Assert.Equal(new ulong[] { 2 }, ReaderCardRules.Directory(new(ReaderDirectory: true), d, 1, id => id != 4));
        Assert.False(new ClubOptions(ReaderDirectory: true).ReaderCards);
    }
    [Fact]
    public void CardFieldsAreValidatedAndProfileErasureRemovesThem()
    {
        var d = new SocialData();
        var p = ReaderCardRules.Edit(new(), "bio", "Fantasy", " First \nSecond");
        Assert.Equal("First\nSecond", p.Favorites);
        Assert.Equal("Fantasy", p.Interests);
        Assert.False(p.ShareProfile);
        Assert.Throws<ArgumentException>(() => ReaderCardRules.CleanFavorites("a\nb\nc\nd\ne\nf"));
        Assert.Throws<ArgumentException>(() => ReaderCardRules.CleanFavorites("a\nA"));
        Assert.Throws<ArgumentException>(() => ReaderCardRules.CleanInterests("a\nb"));
        SocialRules.SetProfile(d, 1, p);
        var copy = d.Snapshot();
        Assert.Equal(p, copy.Profiles[1]);
        PersonalDataRules.EraseSocial(d, 1, PersonalDataCategories.Profile);
        Assert.Empty(d.Profiles);
    }
    [Fact]
    public void RoutesRetainProfileAccessExceptConsentWithdrawal()
    {
        Assert.Equal(Feature.ReaderProfile, FeatureAccessService.SocialAction(["cardedit"]));
        Assert.Equal(Feature.ReaderProfile, FeatureAccessService.SocialAction(["directoryread"]));
        Assert.Equal(Feature.ReaderProfile, FeatureAccessService.SocialAction(["directoryconsent", "1"]));
        Assert.Null(FeatureAccessService.SocialAction(["directoryconsent", "0"]));
    }
}
