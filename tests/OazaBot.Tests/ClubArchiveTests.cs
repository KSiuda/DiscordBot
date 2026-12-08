using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.BookClub;
using OazaBot.Features.BookClub.Publication;
using OazaBot.Features.BookClub.Interactions;

public sealed class ClubArchiveTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static CommunityData Data() => new() { CurrentClubBook = new(1, 10, "Selected", "Author"), Meeting = new(99, 1, Now.AddDays(-7)) };
    [Fact]
    public void CaptureRequiresBothOptionsAndArchivesActualSelectedReading()
    {
        var d = Data();
        d.ClubHistory.Add(new("Round", Now.AddDays(-20), [new(1, 10, "Selected", "Author"), new(2, 20, "Most votes", "Author")], new() { { 1, 2 }, { 2, 5 } }));
        Assert.False(ClubArchiveRules.Capture(d, Now));
        d.Integrations.Club = new(ReadingArchive: true);
        Assert.False(ClubArchiveRules.Capture(d, Now));
        d.Integrations.Club = new(ReadingArchive: true, AutoArchiveReading: true);
        Assert.True(ClubArchiveRules.Capture(d, Now));
        var entry = Assert.Single(d.ReadingArchive);
        Assert.Equal("Selected", entry.Title);
        Assert.Equal(new DateOnly(2026, 11, 1), entry.Month);
        Assert.Equal(2, entry.VotesForBook);
        Assert.Equal(7, entry.VotesTotal);
        Assert.Equal(99UL, entry.EventId);
        Assert.False(ClubArchiveRules.Capture(d, Now));
        var snapshot = d.Snapshot();
        snapshot.ReadingArchive.Clear();
        Assert.Single(d.ReadingArchive);
        PersonalDataRules.Erase(d, 10, PersonalDataCategories.Club);
        Assert.Equal(entry, Assert.Single(d.ReadingArchive));
    }
    [Fact]
    public void HistoricalImportDoesNotInventVotesOrMeeting()
    {
        var d = Data();
        Assert.Throws<ArgumentException>(() => ClubArchiveRules.Import(d, "Old", "Author", "2020-12", null));
        d.Integrations.Club = new(ReadingArchive: true);
        var e = ClubArchiveRules.Import(d, "Old", "Author", "2020-12", null);
        Assert.Null(e.SourceBookId);
        Assert.Null(e.Meeting);
        Assert.Null(e.VotesTotal);
        Assert.Equal(0UL, e.EventId);
        Assert.Throws<ArgumentException>(() => ClubArchiveRules.Import(d, " OLD ", "author", "2020-12", null));
        Assert.Throws<ArgumentException>(() => ClubArchiveRules.Import(d, "Other", "Author", "2020-13", null));
        Assert.Throws<ArgumentException>(() => ClubArchiveRules.Import(d, "Other", "Author", "9999-12", null));
        Assert.Throws<ArgumentException>(() => ClubArchiveRules.Import(d, "Other", "Author", "2020-12", "http://example.org/cover.jpg"));
        var embed = ClubArchiveRules.Render(e, 1, 1, 1);
        Assert.Equal("Old", embed.Title);
        Assert.DoesNotContain(embed.Fields, x => x.Name == "Głosy w rundzie");
    }
    [Fact]
    public async Task ArchivePersistsAndDoesNotMutateLegacyVotingHistory()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "state.json");
            var store = new CommunityStore(path);
            await store.ChangeAsync(d =>
            {
                d.Integrations.Club = new(ReadingArchive: true, AutoArchiveReading: true);
                d.CurrentClubBook = new(1, 10, "Current", "Author");
                d.Meeting = new(99, 1, Now.AddDays(-7));
                d.Phase = ClubPhase.Results;
                d.Proposals.Add(new(2, 20, "Next", "Author"));
                ClubLifecycle.SelectBook(d, 2);
                return true;
            });
            var reopened = new CommunityStore(path);
            Assert.Equal("Current", Assert.Single(reopened.Read(d => d.ReadingArchive)).Title);
            Assert.Equal("Next", reopened.Read(d => d.CurrentClubBook!.Title));
            Assert.Empty(reopened.Read(d => d.ClubHistory));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [Fact]
    public void ArchiveControlsAreScopedToClub()
    {
        var op = FeatureAccessService.PanelAccess("panel:123:ux:archive.0");
        Assert.True(op.Known);
        Assert.Equal(Feature.BookClub, op.Feature);
        Assert.False(op.AdminOnly);
        var admin = FeatureAccessService.PanelAccess("panel:123:modal:clubadmin.archiwum-dodaj");
        Assert.True(admin.Known);
        Assert.True(admin.AdminOnly);
        Assert.Equal(Feature.BookClub, admin.Feature);
    }

    [Fact]
    public void EditsPreserveAggregateHistoryAndRejectStaleControls()
    {
        var d = Data();
        d.Integrations.Club = new(ReadingArchive: true, AutoArchiveReading: true);
        d.ClubHistory.Add(new("Round", Now, [new(1, 10, "Selected", "Author")], new() { { 1, 3 } }));
        Assert.True(ClubArchiveRules.Capture(d, Now));
        var old = Assert.Single(d.ReadingArchive);
        var e = ClubArchiveRules.Edit(d, old.Id, old.Revision, "Corrected", "Author", "2026-11", null);
        Assert.Equal(old.Id, e.Id);
        Assert.Equal(old.SourceBookId, e.SourceBookId);
        Assert.Equal(old.VotesForBook, e.VotesForBook);
        Assert.Equal(old.Meeting, e.Meeting);
        Assert.Equal(1, e.Revision);
        Assert.Throws<ArgumentException>(() => ClubArchiveRules.Remove(d, old.Id, old.Revision));
        ClubArchiveRules.Remove(d, e.Id, e.Revision);
        Assert.Empty(d.ReadingArchive);
        Assert.Single(d.ClubHistory);
    }
    [Fact]
    public void ArchivePublicationRequiresOptInAndPreservesReferenceAfterRemoval()
    {
        var d = Data();
        d.Integrations.Club = new(ReadingArchive: true);
        var e = ClubArchiveRules.Import(d, "Old", "Author", "2020-12", null);
        d.Integrations.Set(IntegrationSlot.ClubArchive, 20);
        var p = new ArchiveCardReservation(1, 20, e.Id, e.Revision, "token");
        Assert.False(ArchiveCardRules.Reserve(d, p));
        d.Integrations.Club = d.Integrations.Club with
        {
            PublishArchive = true
        };
        Assert.True(ArchiveCardRules.Reserve(d, p));
        Assert.False(ArchiveCardRules.Reserve(d, p));
        Assert.Throws<ArgumentException>(() => ClubArchiveRules.Remove(d, e.Id, e.Revision));
        Assert.Throws<ArgumentException>(() => ClubArchiveRules.Edit(d, e.Id, e.Revision, "New", "Author", "2020-12", null));
        Assert.False(ArchiveCardRules.IsOwned(p, 50, 51, new[] { p.Marker }, true));
        Assert.False(ArchiveCardRules.IsOwned(p, 50, 50, new[] { p.Prefix + "other" }, true));
        Assert.True(ArchiveCardRules.IsOwned(p, 50, 50, new[] { p.Marker }, true));
        Assert.True(ArchiveCardRules.Complete(d, p, 123));
        Assert.False(ArchiveCardRules.Reserve(d, p));
        ClubArchiveRules.Remove(d, e.Id, e.Revision);
        Assert.Equal(123UL, ArchiveCardRules.Published(d.Integrations, e.Id)!.MessageId);
        Assert.Null(d.Integrations.PendingArchiveCard);
    }
    [Theory]
    [InlineData("panel:123:ux:archiveedit.id.0")]
    [InlineData("panel:123:modal:ux.archiveedit.id.0")]
    [InlineData("panel:123:ux:archiveremoveok.id.0")]
    [InlineData("panel:123:ux:archivepublish.id.0")]
    public void ManagementRoutesRequireClubOrganizer(string id)
    {
        var op = FeatureAccessService.PanelAccess(id);
        Assert.True(op.Known);
        Assert.True(op.AdminOnly);
        Assert.Equal(Feature.BookClub, op.Feature);
    }

    [Theory]
    [InlineData("otworz", true, "clubround")]
    [InlineData("lista", false, "clubround")]
    [InlineData("karta-miesiaca", true, "clubmeeting")]
    [InlineData("terminy-admin", true, "clubmeeting")]
    [InlineData("archiwum", false, "clubarchive")]
    [InlineData("archiwum-dodaj", true, "clubarchive")]
    [InlineData("odzyskaj-wydarzenie", true, "clubrecovery")]
    [InlineData("archiwum-zwolnij", true, "clubrecovery")]
    public void OrganizerActionsAreGrouped(string action, bool admin, string section)
    {
        Assert.Equal(section, ClubPanelSections.ForAction(action));
        Assert.True(ClubPanelSections.Allows(section, action, admin));
        Assert.False(ClubPanelSections.Allows("club", action, admin));
        var access = FeatureAccessService.PanelAccess("panel:123:nav:" + section);
        Assert.True(access.Known);
        Assert.True(access.AdminOnly);
        Assert.Equal(Feature.BookClub, access.Feature);
        Assert.False(ClubPanelSections.Allows(section, "subscribe", false));
    }
}
