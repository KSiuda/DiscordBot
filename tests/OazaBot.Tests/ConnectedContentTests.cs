using OazaBot.Infrastructure;
using Xunit;

public sealed class ConnectedContentTests
{
    private static ServerIntegrations Configured()
    {
        var settings = new ServerIntegrations();
        settings.Set(IntegrationSlot.BuddyRead, 10);
        settings.Set(IntegrationSlot.ClubCurrentBook, 11);
        return settings;
    }
    private static BookPostLink Link() => new(IntegrationSlot.BuddyRead, 1, 10, 20, ConnectedBook.Create("Ogrody Księżyca", "Steven Erikson"));

    [Fact]
    public void LinksAreExplicitIdempotentAndScopedToCurrentMapping()
    {
        var settings = Configured();
        var link = Link();
        ConnectedContentRules.Link(settings, link, 1);
        ConnectedContentRules.Link(settings, link, 1);
        Assert.Single(settings.BookPosts);
        Assert.Equal(link, Assert.Single(ConnectedContentRules.Candidates(settings, 1, "  OGRODY  księżyca ", "Steven Erikson")));
        Assert.Empty(ConnectedContentRules.Candidates(settings, 2, link.Book.Title, link.Book.Author));
        Assert.Throws<ArgumentException>(() => ConnectedContentRules.Link(settings, link with { GuildId = 2 }, 1));
        Assert.Throws<ArgumentException>(() => ConnectedContentRules.Link(settings, link with { Book = ConnectedBook.Create("Other", "Author") }, 1));
        settings.Set(IntegrationSlot.BuddyRead, 99);
        Assert.Empty(ConnectedContentRules.Candidates(settings, 1, link.Book.Title, link.Book.Author));
        Assert.False(ConnectedContentRules.Unlink(settings, 2, 20));
        Assert.True(ConnectedContentRules.Unlink(settings, 1, 20));
    }

    [Theory]
    [InlineData("https://discord.com/channels/1/20")]
    [InlineData("https://discord.com/channels/1/20/21")]
    public void ParsesDiscordPostReference(string url) => Assert.Equal((1UL, 20UL), ConnectedContentRules.ParsePostUrl(url));

    [Theory]
    [InlineData("https://evil.example/channels/1/20")]
    [InlineData("https://discord.com.evil.example/channels/1/20")]
    [InlineData("https://discord.com@evil.example/channels/1/20")]
    [InlineData("https://discord.com/channels/@me/20")]
    [InlineData("https://discord.com/channels/0/20")]
    [InlineData("http://discord.com/channels/1/20")]
    [InlineData("https://discord.com/channels/1/20/abc")]
    public void RejectsUnsupportedLinks(string url) => Assert.Throws<ArgumentException>(() => ConnectedContentRules.ParsePostUrl(url));

    [Fact]
    public void PublicCardCompareAndSetRejectsStaleWritersAndUnconfiguredTargets()
    {
        var settings = Configured();
        var first = new PublishedCardRef(IntegrationSlot.ClubCurrentBook, 1, 11, 101, "current");
        var next = first with
        {
            MessageId = 102
        };
        Assert.True(ConnectedContentRules.CompareExchangeCard(settings, 1, null, first));
        Assert.False(ConnectedContentRules.CompareExchangeCard(settings, 1, null, next));
        Assert.True(ConnectedContentRules.CompareExchangeCard(settings, 1, first, next));
        Assert.Throws<ArgumentException>(() => ConnectedContentRules.CompareExchangeCard(settings, 1, null, next with { Key = "other" }));
        Assert.Throws<ArgumentException>(() => ConnectedContentRules.CompareExchangeCard(settings, 2, null, next));
        settings.Set(IntegrationSlot.ClubCurrentBook, 12);
        Assert.Throws<ArgumentException>(() => ConnectedContentRules.CompareExchangeCard(settings, 1, next, first));
        Assert.True(ConnectedContentRules.CompareExchangeCard(settings, 1, next, first with
        {
            ChannelId = 12
        }));
    }

    [Fact]
    public async Task ReferencesSurviveRestartAndDoNotAliasSnapshots()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "state.json");
            var store = new CommunityStore(path);
            await store.ChangeAsync(d =>
            {
                d.Integrations = Configured();
                ConnectedContentRules.Link(d.Integrations, Link(), 1);
                ConnectedContentRules.CompareExchangeCard(d.Integrations, 1, null, new(IntegrationSlot.ClubCurrentBook, 1, 11, 101, "current"));
                return true;
            });
            var reopened = new CommunityStore(path);
            var snapshot = reopened.ReadIntegrations();
            Assert.Equal(Link(), Assert.Single(snapshot.BookPosts.Values));
            Assert.Equal(101UL, Assert.Single(snapshot.Cards.Values).MessageId);
            snapshot.BookPosts.Clear();
            snapshot.Cards.Clear();
            Assert.Single(reopened.ReadIntegrations().BookPosts);
            Assert.Single(reopened.ReadIntegrations().Cards);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void ExactIsbnDisambiguatesEditionsAndInvalidIsbnIsRejected()
    {
        var book = ConnectedBook.Create("Title", "Author", "0-306-40615-2");
        Assert.Equal("9780306406157", book.Isbn);
        Assert.True(book.Matches("Other", "Author", "9780306406157"));
        Assert.False(book.Matches("Title", "Author", "9780140328721"));
        Assert.True(book.Matches("title", "author", null));
        Assert.Throws<ArgumentException>(() => ConnectedBook.Create("Title", "Author", "123"));
    }

    [Theory]
    [InlineData("panel:123:nav:integrationlink")]
    [InlineData("panel:123:nav:integrationunlink")]
    [InlineData("panel:123:modal:integrations.link")]
    [InlineData("panel:123:modal:integrations.unlink")]
    public void LinkConfigurationRequiresManageGuild(string id)
    {
        var op = FeatureAccessService.PanelAccess(id);
        Assert.True(op.Known);
        Assert.True(op.AdminOnly);
        Assert.False(FeatureAccessService.Authorize(new FeaturePolicy(), op, Array.Empty<ulong>(), false).Allowed);
    }

    [Theory]
    [InlineData(true, true, 10UL, 10UL, true)]
    [InlineData(false, true, 10UL, 10UL, false)]
    [InlineData(true, false, 10UL, 10UL, false)]
    [InlineData(true, true, 10UL, 20UL, false)]
    [InlineData(true, true, 0UL, 0UL, false)]
    public void AuthorLinkingRequiresOptInAccessAndActualOwnership(bool enabled, bool allowed, ulong actor, ulong owner, bool expected)
        => Assert.Equal(expected, ConnectedContentService.CanLinkOwn(enabled, allowed, actor, owner));

    [Fact]
    public void EditionMatchingIsIndependentAndNeverMatchesDifferentTitlesOrAuthors()
    {
        var settings = new ServerIntegrations();
        settings.Set(IntegrationSlot.BuddyRead, 10);
        var book = ConnectedBook.Create("Title", "Author", "9780306406157");
        ConnectedContentRules.Link(settings, new(IntegrationSlot.BuddyRead, 1, 10, 20, book), 1);
        Assert.Empty(ConnectedContentRules.Candidates(settings, 1, "Title", "Author", "9780140328721"));
        Assert.False(settings.Club.AuthorBookLinks);
        Assert.False(settings.Club.MatchBookEditions);
        settings.Club = settings.Club.Set(ClubOption.MatchBookEditions, "1");
        Assert.Single(ConnectedContentRules.Candidates(settings, 1, " TITLE ", "author", "9780140328721"));
        Assert.Empty(ConnectedContentRules.Candidates(settings, 1, "Different", "Author", "9780140328721"));
        Assert.Empty(ConnectedContentRules.Candidates(settings, 1, "Title", "Different", "9780140328721"));
        Assert.False(settings.Club.AuthorBookLinks);
        Assert.False(settings.Club.LinkedDiscovery);
        Assert.True(settings.Snapshot().Club.MatchBookEditions);
    }
    [Theory]
    [InlineData("panel:123:modal:books.linkpost")]
    [InlineData("panel:123:modal:books.unlinkpost")]
    public void AuthorLinkRoutesRequireLibraryAccess(string route)
    {
        var op = FeatureAccessService.PanelAccess(route);
        Assert.True(op.Known);
        Assert.Equal(Feature.Library, op.Feature);
        Assert.False(op.AdminOnly);
        var policy = new FeaturePolicy();
        policy.Set(Feature.Library, AccessMode.Disabled);
        Assert.False(FeatureAccessService.Authorize(policy, op, Array.Empty<ulong>(), false).Allowed);
    }

    [Theory]
    [InlineData("panel:123:ux:connectpost.456")]
    [InlineData("panel:123:ux:disconnectpost.456")]
    [InlineData("panel:123:modal:ux.connectpost.456")]
    public void ContextShortcutRequiresLibraryAccess(string route)
    {
        var op = FeatureAccessService.PanelAccess(route);
        Assert.True(op.Known);
        Assert.Equal(Feature.Library, op.Feature);
        Assert.False(op.AdminOnly);
        var p = new FeaturePolicy();
        p.Set(Feature.Library, AccessMode.Disabled);
        Assert.False(FeatureAccessService.Authorize(p, op, Array.Empty<ulong>(), false).Allowed);
    }

    [Fact]
    public void ReadShortcutRequiresOptInAndRejectsChangedAssociation()
    {
        var s = new ServerIntegrations();
        s.Set(IntegrationSlot.BuddyRead, 10);
        var link = new BookPostLink(IntegrationSlot.BuddyRead, 1, 10, 20, ConnectedBook.Create("Title", "Author"));
        ConnectedContentRules.Link(s, link, 1);
        Assert.Throws<ArgumentException>(() => ConnectedContentService.RequireReadable(s, 1, 20));
        s.Club = s.Club.Set(ClubOption.PostLibraryShortcut, "1");
        var fingerprint = ConnectedContentService.Fingerprint(link);
        Assert.Equal(link, ConnectedContentService.RequireReadable(s, 1, 20, fingerprint));
        Assert.False(s.Club.AuthorBookLinks);
        Assert.False(s.Club.LinkedDiscovery);
        Assert.Throws<ArgumentException>(() => ConnectedContentService.RequireReadable(s, 2, 20));
        ConnectedContentRules.Unlink(s, 1, 20);
        ConnectedContentRules.Link(s, link with
        {
            Book = ConnectedBook.Create("Other", "Author")
        }, 1);
        Assert.Throws<ArgumentException>(() => ConnectedContentService.RequireReadable(s, 1, 20, fingerprint));
        s.Set(IntegrationSlot.BuddyRead, 11);
        Assert.Throws<ArgumentException>(() => ConnectedContentService.RequireReadable(s, 1, 20));
    }
    [Fact]
    public void AddingFromPostIsOwnerScopedAndPreservesExistingReadingState()
    {
        var d = new CommunityData();
        var book = ConnectedBook.Create("Title", "Author");
        var first = ConnectedContentService.AddToTbr(d, 10, book);
        Assert.True(first.Added);
        var saved = Assert.Single(d.Books);
        Assert.Equal("planowana", saved.Status);
        Assert.Equal(0, saved.Pages);
        d.Books[0] = saved with
        {
            Status = "czytana",
            Pages = 300,
            Progress = 123,
            Note = "private"
        };
        var second = ConnectedContentService.AddToTbr(d, 10, book);
        Assert.False(second.Added);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(123, d.Books[0].Progress);
        Assert.Equal("private", d.Books[0].Note);
        Assert.True(ConnectedContentService.AddToTbr(d, 20, book).Added);
        Assert.Equal(2, d.Books.Count);
    }
    [Fact]
    public void PostTbrControlUsesLibraryAccess()
    {
        var op = FeatureAccessService.PanelAccess("panel:123:ux:posttbr.456.012345678901234567890123");
        Assert.True(op.Known);
        Assert.Equal(Feature.Library, op.Feature);
        Assert.False(op.AdminOnly);
    }

    [Fact]
    public void DiscoveryUsesOnlyOwnSelectedShelfAndAccessibleCurrentLinks()
    {
        var s = new ServerIntegrations();
        s.Set(IntegrationSlot.BuddyRead, 10);
        s.Set(IntegrationSlot.Reviews, 11);
        BookPostLink Link(ulong thread, string title, IntegrationSlot slot = IntegrationSlot.BuddyRead) => new(slot, 1, s.Get(slot), thread, ConnectedBook.Create(title, "Author"));
        foreach (var link in new[] { Link(20, "Planned"), Link(21, "Reading"), Link(22, "Other user"), Link(23, "Hidden"), Link(24, "Planned", IntegrationSlot.Reviews) })
            ConnectedContentRules.Link(s, link, 1);
        Book[] books = [new(1, 10, "Planned", "Author", 100, DateTimeOffset.UtcNow, "planowana"), new(2, 10, "Reading", "Author", 100, DateTimeOffset.UtcNow, "czytana"), new(3, 20, "Other user", "Author", 100, DateTimeOffset.UtcNow, "planowana"), new(4, 10, "Hidden", "Author", 100, DateTimeOffset.UtcNow, "planowana")];
        Assert.Empty(ConnectedContentRules.Discover(s, 1, 10, books, "all", _ => true));
        s.Club = s.Club.Set(ClubOption.ShelfDiscussionDiscovery, "1");
        Assert.False(s.Club.LinkedDiscovery);
        Assert.Equal(new ulong[] { 20, 24 }, ConnectedContentRules.Discover(s, 1, 10, books, "planowana", x => x.ThreadId != 23).Select(x => x.Link.ThreadId));
        Assert.Equal(21UL, Assert.Single(ConnectedContentRules.Discover(s, 1, 10, books, "czytana", _ => true)).Link.ThreadId);
        Assert.Equal(new ulong[] { 21, 20, 24 }, ConnectedContentRules.Discover(s, 1, 10, books, "all", x => x.ThreadId != 23).Select(x => x.Link.ThreadId));
        s.Set(IntegrationSlot.Reviews, 12);
        Assert.Equal(20UL, Assert.Single(ConnectedContentRules.Discover(s, 1, 10, books, "planowana", x => x.ThreadId != 23)).Link.ThreadId);
        Assert.Empty(ConnectedContentRules.Discover(s, 2, 10, books, "all", _ => true));
    }
    [Fact]
    public void DiscoveryRespectsIsbnAndDeduplicatesPostsAcrossEditions()
    {
        var s = new ServerIntegrations();
        s.Set(IntegrationSlot.BuddyRead, 10);
        s.Club = new(ShelfDiscussionDiscovery: true);
        var link = new BookPostLink(IntegrationSlot.BuddyRead, 1, 10, 20, ConnectedBook.Create("Title", "Author", "9780306406157"));
        ConnectedContentRules.Link(s, link, 1);
        Book[] books = [new(1, 10, "Title", "Author", 0, DateTimeOffset.UtcNow, "planowana", Isbn: "9780140328721"), new(2, 10, "Different title", "Author", 0, DateTimeOffset.UtcNow, "planowana", Isbn: "9780306406157")];
        Assert.Equal(2, Assert.Single(ConnectedContentRules.Discover(s, 1, 10, books, "all", _ => true)).Book.Id);
        s.Club = s.Club.Set(ClubOption.MatchBookEditions, "1");
        Assert.Single(ConnectedContentRules.Discover(s, 1, 10, books, "all", _ => true));
        Assert.Empty(ConnectedContentRules.Discover(s, 1, 10, books, "all", _ => false));
    }
    [Theory]
    [InlineData("panel:123:ux:discussions.planowana.0")]
    [InlineData("panel:123:ux:discussionshelf")]
    public void ShelfDiscoveryRequiresLibraryAccess(string route)
    {
        var op = FeatureAccessService.PanelAccess(route);
        Assert.True(op.Known);
        Assert.Equal(Feature.Library, op.Feature);
        Assert.False(op.AdminOnly);
    }

    [Fact]
    public void PostCardReservationRequiresOptInAndBlocksDuplicatePublication()
    {
        var s = new ServerIntegrations();
        s.Set(IntegrationSlot.BuddyRead, 10);
        var link = new BookPostLink(IntegrationSlot.BuddyRead, 1, 10, 20, ConnectedBook.Create("Title", "Author"));
        ConnectedContentRules.Link(s, link, 1);
        var p = new PostCardReservation(1, 20, ConnectedContentService.Fingerprint(link), "token");
        Assert.False(PostCardRules.Reserve(s, p));
        s.Club = s.Club.Set(ClubOption.ThreadBookCards, "1");
        Assert.False(s.Club.AuthorBookLinks);
        Assert.True(PostCardRules.Reserve(s, p));
        Assert.False(PostCardRules.Reserve(s, p));
        Assert.Throws<ArgumentException>(() => ConnectedContentRules.Unlink(s, 1, 20));
        var copy = s.Snapshot();
        Assert.Equal(p, copy.PendingPostCards[20]);
        Assert.True(PostCardRules.Complete(s, p, 123));
        Assert.False(PostCardRules.Reserve(s, p));
        Assert.Equal(p.Marker, PostCardRules.Marker(s.PostCards[20]));
        Assert.True(ConnectedContentRules.Unlink(s, 1, 20));
        Assert.False(PostCardRules.Eligible(s, p));
        Assert.Equal(123UL, s.PostCards[20].MessageId);
        Assert.False(PostCardRules.IsOwned(p.Marker, 100, 101, new[] { p.Marker }));
        Assert.True(PostCardRules.IsOwned(p.Marker, 100, 100, new[] { p.Marker }));
    }
    [Theory]
    [InlineData(true, true, false, 10UL, 10UL, true)]
    [InlineData(true, true, true, 10UL, 20UL, true)]
    [InlineData(true, true, false, 10UL, 20UL, false)]
    [InlineData(false, true, true, 10UL, 10UL, false)]
    [InlineData(true, false, true, 10UL, 10UL, false)]
    public void PostCardPublicationRequiresOwnerOrAdminAndOptIn(bool enabled, bool library, bool admin, ulong actor, ulong owner, bool expected)
        => Assert.Equal(expected, PostCardRules.CanPublish(enabled, library, admin, actor, owner));
    [Fact]
    public void SearchExplicitDiscussionsWithoutShelfAndNeverReturnsHiddenOrOtherGuildReferences()
    {
        var settings = Configured();
        settings.Club = settings.Club.Set(ClubOption.LinkedDiscovery, "1");
        ConnectedContentRules.Link(settings, Link(), 1);
        ConnectedContentRules.Link(settings, new(IntegrationSlot.BuddyRead, 1, 10, 21, ConnectedBook.Create("Ogrody Księżyca", "Steven Erikson")), 1);
        Assert.Equal(20UL, Assert.Single(ConnectedContentRules.Search(settings, 1, "ogrody", link => link.ThreadId != 21)).ThreadId);
        Assert.Equal(new ulong[] { 21, 20 }, ConnectedContentRules.Search(settings, 1, "erikson", _ => true).Select(link => link.ThreadId));
        Assert.Empty(ConnectedContentRules.Search(settings, 2, "ogrody", _ => true));
        settings.Club = settings.Club.Set(ClubOption.LinkedDiscovery, "0");
        Assert.Empty(ConnectedContentRules.Search(settings, 1, "ogrody", _ => true));
    }

    [Fact]
    public void SearchSupportsIsbnAndRejectsEmptyQueries()
    {
        var settings = Configured();
        settings.Club = settings.Club.Set(ClubOption.LinkedDiscovery, "1");
        ConnectedContentRules.Link(settings, new(IntegrationSlot.BuddyRead, 1, 10, 20, ConnectedBook.Create("Title", "Author", "9780306406157")), 1);
        Assert.Single(ConnectedContentRules.Search(settings, 1, "0-306-40615-2", _ => true));
        Assert.Throws<ArgumentException>(() => ConnectedContentRules.Search(settings, 1, " ", _ => true));
    }
}
