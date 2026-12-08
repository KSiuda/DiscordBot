using OazaBot.Infrastructure;
using Xunit;

public sealed class FeatureAccessTests
{
    [Fact]
    public void AnySelectedRoleGrantsAccessWithoutNumericLevels()
    {
        var p = new FeaturePolicy();
        p.Set(Feature.Library, AccessMode.Roles, [12, 13]);
        p.Set(Feature.Bingo, AccessMode.Roles, [13, 90]);
        Assert.True(FeatureAccessService.Evaluate(p, Feature.Library, new ulong[] { 12 }).Allowed);
        Assert.True(FeatureAccessService.Evaluate(p, Feature.Library, new ulong[] { 13 }).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p, Feature.Library, new ulong[] { 11, 99 }).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p, Feature.Bingo, new ulong[] { 90 }).Allowed);
        Assert.True(FeatureAccessService.Evaluate(p, Feature.Bingo, new ulong[] { 12, 90 }).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p, Feature.Bingo, new ulong[] { 12 }).Allowed);
    }
    [Fact]
    public void ClubRetainsExplicitRoleRestriction()
    {
        var p = new FeaturePolicy();
        p.Set(Feature.BookClub, AccessMode.Roles, [90]);
        Assert.True(FeatureAccessService.Evaluate(p, Feature.BookClub, new ulong[] { 90 }).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p, Feature.BookClub, new ulong[] { 13 }).Allowed);
        Assert.True(FeatureAccessService.Evaluate(p, Feature.BookClub, Array.Empty<ulong>(), admin: true).Allowed);
        Assert.Throws<ArgumentException>(() => p.Set(Feature.BookClub, AccessMode.Everyone));
    }
    [Fact]
    public void UnconfiguredModulesAreAdministrationOnly()
    {
        var p = new FeaturePolicy();
        foreach (var f in Enum.GetValues<Feature>())
        {
            Assert.False(FeatureAccessService.Evaluate(p, f, new ulong[] { 10 }).Allowed);
            Assert.Equal(AccessMode.Administration, p.Mode(f));
            Assert.True(FeatureAccessService.Evaluate(p, f, Array.Empty<ulong>(), admin: true).Allowed);
        }
        p.Set(Feature.Library, AccessMode.Roles, [10]);
        p.Set(Feature.Bingo, AccessMode.Everyone);
        Assert.True(FeatureAccessService.Evaluate(p, Feature.Library, new ulong[] { 10 }).Allowed);
        Assert.True(FeatureAccessService.Evaluate(p, Feature.Library, Array.Empty<ulong>(), admin: true).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p, Feature.Bingo, Array.Empty<ulong>()).Allowed);
        Assert.True(FeatureAccessService.Evaluate(p, Feature.Bingo, new ulong[] { 10 }).Allowed);
        p.Set(Feature.Bingo, AccessMode.Disabled);
        p.Set(Feature.BookClub, AccessMode.Disabled);
        Assert.False(FeatureAccessService.Evaluate(p, Feature.Bingo, new ulong[] { 10 }).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p, Feature.Bingo, Array.Empty<ulong>(), admin: true).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p, Feature.BookClub, new ulong[] { 90 }, admin: true).Allowed);
        Assert.True(FeatureAccessService.ShowButton(new(false, "disabled"), true));
        Assert.False(FeatureAccessService.ShowButton(new(false, "disabled"), false));
        Assert.Throws<ArgumentException>(() => p.Set(Feature.Library, AccessMode.Roles, []));
        Assert.Throws<ArgumentException>(() => p.Set(Feature.Library, AccessMode.Roles, [0UL]));
        Assert.Throws<ArgumentException>(() => p.Set(Feature.Library, AccessMode.Roles, Enumerable.Range(1, 26).Select(n => (ulong)n)));
    }
    [Fact]
    public void LegacyThresholdMigrationPreservesExactRoleEligibility()
    {
        var p = new FeaturePolicy { LevelRoles = new() { { 10, 1 }, { 11, 2 }, { 12, 11 }, { 13, 21 } }, Minimum = new() { { Feature.Library, 11 }, { Feature.Bingo, -1 }, { Feature.Reminders, 0 }, { Feature.Challenges, 999 } }, ClubRoleId = 90 };
        p.MigrateLegacy();
        Assert.Equal(new ulong[] { 12, 13 }, p.Rule(Feature.Library).RoleIds);
        Assert.Equal(new ulong[] { 90 }, p.Rule(Feature.BookClub).RoleIds);
        Assert.Equal(AccessMode.Disabled, p.Mode(Feature.Bingo));
        Assert.Equal(AccessMode.Everyone, p.Mode(Feature.Reminders));
        Assert.Equal(AccessMode.Administration, p.Mode(Feature.Challenges));
        Assert.Empty(p.LevelRoles);
        Assert.Empty(p.Minimum);
        Assert.Equal(0UL, p.ClubRoleId);
        p.MigrateLegacy();
        Assert.Equal(new ulong[] { 12, 13 }, p.Rule(Feature.Library).RoleIds);
    }
    [Theory]
    [InlineData("panel:123:nav:clubadmin", Feature.BookClub)]
    [InlineData("panel:123:modal:clubadmin.wydarzenie", Feature.BookClub)]
    [InlineData("panel:123:vote:old-1", Feature.BookClub)]
    [InlineData("panel:123:ux:confirm.clubadmin.reset-old", Feature.BookClub)]
    [InlineData("panel:123:modal:ux.date.round-old.20270101", Feature.BookClub)]
    [InlineData("panel:123:modal:ux.search.club", Feature.BookClub)]
    [InlineData("panel:123:ux:bookedit.5.status", Feature.Library)]
    [InlineData("panel:123:modal:ux.import", Feature.Library)]
    [InlineData("panel:123:modal:ux.date.reschedule-5.20270101", Feature.Reminders)]
    [InlineData("panel:123:ux:remremove.5", Feature.Reminders)]
    [InlineData("panel:123:nav:reminderadmin", Feature.Reminders)]
    [InlineData("panel:123:ux:confirm.reminderadmin.remove-5", Feature.Reminders)]
    [InlineData("panel:123:modal:ux.date.event.20270101", Feature.BookClub)]
    public void OldPanelActionsAreChecked(string id, Feature feature) => Assert.Equal(feature, FeatureAccessService.PanelComponent(id));
    [Theory]
    [InlineData("pickbook.buddy.0.0", Feature.BuddyRead)]
    [InlineData("confirmed.board.1", Feature.Bingo)]
    [InlineData("privacy.stats.1", Feature.CommunityStatistics)]
    [InlineData("readerpage.1.0", Feature.ReaderProfile)]
    [InlineData("startbook.2", Feature.RandomTbr)]
    [InlineData("contestrem.id", Feature.LiteraryContests)]
    public void SocialActionsAreChecked(string id, Feature feature) => Assert.Equal(feature, FeatureAccessService.SocialAction(id.Split('.')));
    [Fact]
    public void PrivacyRevocationAndErasureRemainAccessible()
    {
        Assert.Null(FeatureAccessService.SocialAction(["privacy", "stats", "0"]));
        Assert.Null(FeatureAccessService.SocialAction(["privacy", "profile", "0"]));
        Assert.Null(FeatureAccessService.SocialAction(["eraseyes"]));
        Assert.Throws<ArgumentException>(() => FeatureAccessService.SocialAction(["unknown"]));
    }
    [Fact]
    public async Task PoliciesPersistAndRemainIsolatedAcrossStores()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var a = new CommunityStore(Path.Combine(dir, "a.json"));
            var b = new CommunityStore(Path.Combine(dir, "b.json"));
            await a.ChangeAccessAsync(1, p => { p.Set(Feature.Library, AccessMode.Roles, [10]); p.Set(Feature.BookClub, AccessMode.Roles, [90]); });
            var detached = a.ReadAccess();
            detached.Rule(Feature.BookClub).RoleIds[0] = 91;
            detached.Rules.Clear();
            Assert.Equal(new ulong[] { 90 }, a.ReadAccess().Rule(Feature.BookClub).RoleIds);
            Assert.Equal(AccessMode.Administration, b.ReadAccess().Mode(Feature.BookClub));
            await a.ChangeSocialAsync(d => true);
            var reload = new CommunityStore(Path.Combine(dir, "a.json"));
            Assert.True(FeatureAccessService.Evaluate(reload.ReadAccess(), Feature.Library, new ulong[] { 10 }).Allowed);
            Assert.Equal(new ulong[] { 90 }, reload.ReadAccess().Rule(Feature.BookClub).RoleIds);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
