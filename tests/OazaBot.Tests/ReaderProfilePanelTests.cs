using OazaBot.Features.ReaderProfiles.Interactions;
using OazaBot.Infrastructure;
using Xunit;

public sealed class ReaderProfilePanelTests
{
    [Fact]
    public void EmptyCardHasPlaceholderAndNoEmptySections()
    {
        Assert.Equal("Jeszcze bez opisu.", ReaderProfilePanel.ReaderCardBody(new ReaderProfile()));
    }

    [Fact]
    public void CardEscapesUserTextAndDoesNotIncludeConsentMetadata()
    {
        var profile = new ReaderProfile(ShareProfile: true, ShareLibrary: true,
            Bio: "*Bio* <@42>", Interests: "_Fantasy_", Favorites: "First\n[Second]");
        var body = ReaderProfilePanel.ReaderCardBody(profile);

        Assert.Contains(@"\*Bio\* ‹@42›", body);
        Assert.Contains(@"\_Fantasy\_", body);
        Assert.Contains(@"• First", body);
        Assert.Contains(@"• \[Second\]", body);
        Assert.DoesNotContain("ShareLibrary", body);
    }
}
