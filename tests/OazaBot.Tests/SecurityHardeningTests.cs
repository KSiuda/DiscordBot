using OazaBot.Infrastructure;
using Xunit;
public sealed class SecurityHardeningTests
{
    [Theory]
    [InlineData("panel:123:ux:unregistered")]
    [InlineData("panel:123:nav:future-module")]
    [InlineData("panel:123:modal:ux.date.unknown.20270101")]
    [InlineData("panel:123:garbage:books")]
    [InlineData("panel:0:nav:home")]
    public void UnknownOperationsFailClosedEvenForAdmin(string id)
    {
        var op = FeatureAccessService.PanelAccess(id);
        Assert.False(op.Known);
        Assert.False(FeatureAccessService.Authorize(new(), op, Array.Empty<ulong>(), true).Allowed);
    }
    [Theory]
    [InlineData("panel:123:ux:question")]
    [InlineData("panel:123:modal:ux.threadsave.456")]
    [InlineData("panel:123:nav:admin")]
    [InlineData("panel:123:nav:reminderadmin")]
    [InlineData("panel:123:modal:reminderadmin.termin-grupowy")]
    [InlineData("panel:123:ux:calendar.event.20270101")]
    [InlineData("panel:123:modal:ux.date.event.20270101")]
    [InlineData("panel:123:ux:date.round-old.0")]
    [InlineData("panel:123:ux:modlist.0")]
    public void AdminOperationsCannotBeOpenedByOrdinaryUser(string id)
    {
        var p = new FeaturePolicy { ClubRoleId = 90 };
        var op = FeatureAccessService.PanelAccess(id);
        Assert.True(op.Known);
        Assert.True(op.AdminOnly);
        Assert.False(FeatureAccessService.Authorize(p, op, new ulong[] { 90 }, false).Allowed);
        Assert.True(FeatureAccessService.Authorize(p, op, Array.Empty<ulong>(), true).Allowed);
    }
    [Fact]
    public async Task AccessAuditPersistsOnlyRealChangesAndIsBounded()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "a.json");
            var store = new CommunityStore(path);
            await store.ChangeAccessAsync(5, p => p.Set(Feature.Library, AccessMode.Roles, [10]));
            await store.ChangeAccessAsync(5, p => p.Set(Feature.Library, AccessMode.Roles, [10]));
            await store.ChangeAccessAsync(7, p => p.Set(Feature.BookClub, AccessMode.Roles, [90]));
            var reload = new CommunityStore(path);
            var entries = reload.RecentAccessAudit();
            Assert.Equal(2, entries.Length);
            Assert.Equal(7UL, entries[0].Actor);
            Assert.Equal("role: 90", entries[0].After);
            Assert.Equal("administracja", entries[1].Before);
            Assert.Equal("role: 10", entries[1].After);
            var list = new List<AccessAuditEntry>();
            var a = new FeaturePolicy();
            var b = new FeaturePolicy { ClubRoleId = 90 };
            for (var i = 0; i < 600; i++)
                AccessAuditRules.Record(list, a, b, 5, DateTimeOffset.UtcNow);
            Assert.Equal(AccessAuditRules.Limit, list.Count);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
