using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.CommonReadings;

public sealed class CommonReadingTests
{
    [Fact]
    public void ConsentIsIndependentAndRevokedWithEitherRequiredShare()
    {
        var s = new SocialData();
        SocialRules.SetProfile(s, 1, new(ShareProfile: true, ShareLibrary: true));
        Assert.False(CommonReadingRules.Consented(SocialRules.Profile(s, 1)));
        SocialRules.SetProfile(s, 1, SocialRules.Profile(s, 1) with
        {
            ShareCommonReadings = true
        });
        Assert.True(CommonReadingRules.Consented(SocialRules.Profile(s, 1)));
        Assert.False(CommonReadingRules.Enabled(new(), SocialRules.Profile(s, 1), true, true));
        Assert.False(CommonReadingRules.Enabled(new(CommonReadingDiscovery: true), SocialRules.Profile(s, 1), true, false));
        SocialRules.SetProfile(s, 1, SocialRules.Profile(s, 1) with
        {
            ShareLibrary = false
        });
        Assert.False(SocialRules.Profile(s, 1).ShareCommonReadings);
        SocialRules.SetProfile(s, 1, new(ShareProfile: false, ShareLibrary: true, ShareCommonReadings: true));
        Assert.False(SocialRules.Profile(s, 1).ShareCommonReadings);
    }
    [Fact]
    public void CandidatesExcludeNonparticipantsAndUnavailableMembers()
    {
        var s = new SocialData();
        foreach (ulong id in new ulong[] { 1, 2, 3, 4 })
            SocialRules.SetProfile(s, id, new(ShareProfile: true, ShareLibrary: true, ShareCommonReadings: id != 3));
        Assert.Equal(new ulong[] { 2 }, CommonReadingRules.Candidates(new(CommonReadingDiscovery: true), s, 1, id => id != 4));
        Assert.Empty(CommonReadingRules.Candidates(new(), s, 1, _ => true));
        Assert.Empty(CommonReadingRules.Candidates(new(CommonReadingDiscovery: true), s, 3, _ => true));
    }
    [Fact]
    public void CompareUsesOwnerStatusAndIdentityWithoutExposingOtherFields()
    {
        SharedReading[] rows = [new(1, "Title", "Author", "9780306406157", "czytana"), new(2, "Title", "Author", "9780140328721", "planowana"), new(2, "Other", "Author", null, "porzucona"), new(1, "Other", "Author", null, "planowana"), new(3, "Title", "Author", "9780306406157", "przeczytana")];
        Assert.Empty(CommonReadingRules.Compare(1, 2, rows, rows, false));
        var m = Assert.Single(CommonReadingRules.Compare(1, 2, rows, rows, true));
        Assert.Equal("Title", m.Title);
        Assert.Equal("czytana", m.Mine);
        Assert.Equal("planowana", m.Theirs);
        Assert.Empty(CommonReadingRules.Compare(1, 1, rows, rows, true));
    }
    [Fact]
    public async Task SharedReadingsRepositoryScopesAndProjectsSelectedOwners()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            await store.ChangeAsync(d => { d.Books.Add(new(1, 1, "First", "Author", 100, DateTimeOffset.UtcNow, "czytana", 20, 8, "private")); d.Books.Add(new(2, 2, "Second", "Author", 100, DateTimeOffset.UtcNow, "planowana")); d.Books.Add(new(3, 3, "Third", "Author", 100, DateTimeOffset.UtcNow, "porzucona")); return true; });
            var lib = new LibraryRepository(store);
            var r = Assert.Single(await lib.SharedReadingsAsync(new() { 1, 3 }));
            Assert.Equal(1UL, r.Owner);
            Assert.Equal("First", r.Title);
            await Assert.ThrowsAsync<ArgumentException>(async () => await lib.SharedReadingsAsync(Enumerable.Range(1, 12).Select(x => (ulong)x).ToHashSet()));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [Fact]
    public void WithdrawalDoesNotRequireFeatureAccess()
    {
        Assert.Null(FeatureAccessService.SocialAction(["commonconsent", "0"]));
        Assert.Equal(Feature.ReaderProfile, FeatureAccessService.SocialAction(["commonreader"]));
    }
}
