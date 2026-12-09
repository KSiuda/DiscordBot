using OazaBot.Infrastructure;
using Xunit;

public sealed class BookDiscussionReferenceTests
{
    private static ServerIntegrations Configured()
    {
        var s = new ServerIntegrations();
        s.Set(IntegrationSlot.ClubDiscussion, 10);
        s.Club = s.Club.Set(ClubOption.AuthorBookLinks, "1").Set(ClubOption.LinkedDiscovery, "1");
        return s;
    }

    private static BookDiscussionReference Reference(ulong owner = 42, ulong message = 30)
        => new(1, 20, 10, message, owner, ConnectedBook.Create("Cienioryt", "Krzysztof Piskorski"));

    [Fact]
    public void MessageAndThreadLinksAreDistinctIdempotentAndScoped()
    {
        var s = Configured();
        var message = Reference();
        var thread = Reference(message: 0);
        BookDiscussionRules.Link(s, message, 1);
        BookDiscussionRules.Link(s, message, 1);
        BookDiscussionRules.Link(s, thread, 1);
        Assert.Equal(new[] { message, thread }, BookDiscussionRules.Candidates(s, 1, "cienioryt"));
        Assert.Empty(BookDiscussionRules.Candidates(s, 2, "cienioryt"));
        Assert.False(BookDiscussionRules.Unlink(s, 1, 43, 20, 30));
        Assert.False(BookDiscussionRules.Unlink(s, 2, 42, 20, 30));
        Assert.Equal("https://discord.com/channels/1/20/30", message.Url);
        Assert.Equal("https://discord.com/channels/1/20", thread.Url);
        s.Set(IntegrationSlot.ClubDiscussion, 11);
        Assert.Empty(BookDiscussionRules.Candidates(s, 1, "cienioryt"));
        Assert.True(BookDiscussionRules.Unlink(s, 1, 42, 20, 30));
    }

    [Fact]
    public void ExportEraseAndSnapshotRetainOnlyCorrectOwnerReferences()
    {
        var d = new CommunityData { Integrations = Configured() };
        BookDiscussionRules.Link(d.Integrations, Reference(), 1);
        BookDiscussionRules.Link(d.Integrations, Reference(43, 31), 1);
        var snapshot = d.Snapshot();
        var exported = System.Text.Json.JsonSerializer.Serialize(PrivacyFeature.SelectOwn(d, 42));
        Assert.Contains("Cienioryt", exported);
        Assert.Contains("\"MessageId\":30", exported);
        Assert.DoesNotContain("\"MessageId\":31", exported);
        PersonalDataRules.Erase(d, 42, PersonalDataCategories.Library);
        Assert.Equal(43UL, Assert.Single(d.Integrations.BookReferences.Values).Owner);
        Assert.Equal(new[] { 42UL, 43UL }, snapshot.Integrations.BookReferences.Values.Select(x => x.Owner).Order());
    }

    [Theory]
    [InlineData("https://discord.com/channels/1/20/30", 30UL)]
    [InlineData("https://discord.com/channels/1/20", 0UL)]
    public void ParseRetainsExactMessageIdentity(string url, ulong message)
        => Assert.Equal((1UL, 20UL, message), BookDiscussionRules.Parse(url));
    [Fact]
    public void ContextCommandRequiresOptInLibraryAndMappedReferenceChannel()
    {
        var settings = Configured();
        var policy = new FeaturePolicy();
        Assert.NotEqual(CommandAudience.Hidden, FeatureDependencies.Audience(PanelFeature.LinkReferenceMessageCommand, policy, settings));
        settings.Club = settings.Club.Set(ClubOption.AuthorBookLinks, "0");
        Assert.Equal(CommandAudience.Hidden, FeatureDependencies.Audience(PanelFeature.LinkReferenceMessageCommand, policy, settings));
        settings.Club = settings.Club.Set(ClubOption.AuthorBookLinks, "1");
        settings.Set(IntegrationSlot.ClubDiscussion, 0);
        Assert.Equal(CommandAudience.Hidden, FeatureDependencies.Audience(PanelFeature.LinkReferenceMessageCommand, policy, settings));
    }
}
