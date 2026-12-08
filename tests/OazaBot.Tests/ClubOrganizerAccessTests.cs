using OazaBot.Infrastructure;
using Xunit;

public sealed class ClubOrganizerAccessTests
{
    private const ulong MemberRole = 10;
    private const ulong OrganizerRole = 20;
    private static FeaturePolicy Policy()
    {
        var p = new FeaturePolicy();
        p.Set(Feature.BookClub, AccessMode.Roles, new[] { MemberRole });
        return p;
    }
    private static readonly ulong[] Organizer = [MemberRole, OrganizerRole];

    [Fact]
    public void DelegationRequiresBothConfiguredClubAccessAndOrganizerRole()
    {
        var p = Policy();
        Assert.True(FeatureAccessService.CanManageClub(p, Organizer, false, OrganizerRole));
        Assert.False(FeatureAccessService.CanManageClub(p, new[] { MemberRole }, false, OrganizerRole));
        Assert.False(FeatureAccessService.CanManageClub(p, new[] { OrganizerRole }, false, OrganizerRole));
        Assert.False(FeatureAccessService.CanManageClub(p, Organizer, false, 0));
        Assert.False(FeatureAccessService.CanManageClub(p, Organizer, false, 99));
        Assert.True(FeatureAccessService.CanManageClub(p, Array.Empty<ulong>(), true, 0));
        p.Set(Feature.BookClub, AccessMode.Disabled);
        Assert.False(FeatureAccessService.CanManageClub(p, Organizer, false, OrganizerRole));
        Assert.False(FeatureAccessService.CanManageClub(p, Organizer, true, OrganizerRole));
    }

    [Theory]
    [InlineData("panel:123:nav:clubadmin")]
    [InlineData("panel:123:action:clubadmin")]
    [InlineData("panel:123:modal:clubadmin.reset")]
    [InlineData("panel:123:ux:current.0")]
    [InlineData("panel:123:ux:modlist.0")]
    [InlineData("panel:123:ux:confirm.clubadmin.reset-round")]
    [InlineData("panel:123:ux:calendar.round-abc.20261205")]
    [InlineData("panel:123:modal:ux.roundnone.abc")]
    public void ClubManagementRoutesAllowOrganizerButNotOrdinaryMember(string id)
    {
        var p = Policy();
        var operation = FeatureAccessService.PanelAccess(id);
        Assert.True(operation.Known);
        Assert.True(operation.AdminOnly);
        Assert.Equal(Feature.BookClub, operation.Feature);
        Assert.True(FeatureAccessService.Authorize(p, operation, Organizer, false, OrganizerRole).Allowed);
        Assert.False(FeatureAccessService.Authorize(p, operation, new[] { MemberRole }, false, OrganizerRole).Allowed);
        Assert.False(FeatureAccessService.Authorize(p, operation, Organizer, false, 0).Allowed);
        p.Set(Feature.BookClub, AccessMode.Disabled);
        Assert.False(FeatureAccessService.Authorize(p, operation, Organizer, false, OrganizerRole).Allowed);
    }

    [Theory]
    [InlineData("panel:123:nav:admin")]
    [InlineData("panel:123:nav:integrations")]
    [InlineData("panel:123:modal:integrations.ClubOrganizerRole")]
    [InlineData("panel:123:nav:reminderadmin")]
    [InlineData("panel:123:nav:daily")]
    [InlineData("panel:123:nav:threads")]
    [InlineData("panel:123:ux:confirm.daily.teraz")]
    public void OrganizerDoesNotAcquireOtherAdministrativePermissions(string id)
    {
        var p = Policy();
        p.Set(Feature.Reminders, AccessMode.Everyone);
        var operation = FeatureAccessService.PanelAccess(id);
        Assert.True(operation.Known);
        Assert.True(operation.AdminOnly);
        Assert.False(FeatureAccessService.Authorize(p, operation, Organizer, false, OrganizerRole).Allowed);
    }

    [Theory]
    [InlineData("karta", true)]
    [InlineData("wyniki", true)]
    [InlineData("dyskusja", true)]
    [InlineData("wydarzenie", true)]
    [InlineData("otworz", false)]
    [InlineData("zamknij", false)]
    [InlineData("reset", false)]
    [InlineData("moderuj", false)]
    [InlineData("current", false)]
    [InlineData("visibility", false)]
    public void LegacyArbitraryChannelAndEventOperationsRemainAdminOnly(string action, bool expected)
        => Assert.Equal(expected, FeatureAccessService.ClubActionRequiresServerAdmin(action));
}
