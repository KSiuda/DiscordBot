using OazaBot.Infrastructure;
using Xunit;

public sealed class FeatureAccessTests
{
    [Fact]
    public void HighestRoleWinsAndRolesDoNotStack()
    {
        var p=new FeaturePolicy{LevelRoles=new(){{10,1},{11,2},{12,11},{13,21}},Minimum=new(){{Feature.Library,11},{Feature.Bingo,21}}};
        Assert.Equal(21,FeatureAccessService.Level(p,new ulong[]{10,11,12,13}));
        Assert.True(FeatureAccessService.Evaluate(p,Feature.Library,new ulong[]{12}).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p,Feature.Bingo,new ulong[]{10,11,12}).Allowed);
        Assert.True(FeatureAccessService.Evaluate(p,Feature.Bingo,new ulong[]{13}).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p,Feature.Library,new ulong[]{999}).Allowed);
    }
    [Fact]
    public void ClubRequiresExplicitRoleRegardlessOfLevel()
    {
        var p=new FeaturePolicy{LevelRoles=new(){{13,21}},ClubRoleId=90};
        Assert.True(FeatureAccessService.Evaluate(p,Feature.BookClub,new ulong[]{90}).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p,Feature.BookClub,new ulong[]{13}).Allowed);
        p.ClubRoleId=0;Assert.False(FeatureAccessService.Evaluate(p,Feature.BookClub,new ulong[]{90,13}).Allowed);
    }
    [Fact]
    public void UnconfiguredModulesAreAdministrationOnly()
    {
        var p=new FeaturePolicy{LevelRoles=new(){{10,100}}};
        foreach(var f in Enum.GetValues<Feature>()){
            Assert.False(FeatureAccessService.Evaluate(p,f,Array.Empty<ulong>()).Allowed);
            Assert.False(FeatureAccessService.Evaluate(p,f,new ulong[]{10}).Allowed);
            Assert.Equal(-2,p.Threshold(f));
            Assert.True(FeatureAccessService.Evaluate(p,f,Array.Empty<ulong>(),admin:true).Allowed);
        }
        p.Minimum[Feature.Library]=1;
        Assert.False(FeatureAccessService.Evaluate(p,Feature.Library,Array.Empty<ulong>()).Allowed);
        Assert.True(FeatureAccessService.Evaluate(p,Feature.Library,new ulong[]{10}).Allowed);
        Assert.True(FeatureAccessService.Evaluate(p,Feature.Library,Array.Empty<ulong>(),admin:true).Allowed);
        p.Minimum[Feature.Bingo]=0;
        Assert.True(FeatureAccessService.Evaluate(p,Feature.Bingo,Array.Empty<ulong>()).Allowed);
        p.Minimum[Feature.Bingo]=-1;
        Assert.False(FeatureAccessService.Evaluate(p,Feature.Bingo,new ulong[]{10}).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p,Feature.Bingo,Array.Empty<ulong>(),admin:true).Allowed);
        p.Minimum[Feature.BookClub]=-1;p.ClubRoleId=90;
        Assert.False(FeatureAccessService.Evaluate(p,Feature.BookClub,new ulong[]{90},admin:true).Allowed);
        Assert.True(FeatureAccessService.ShowButton(new(false,"disabled"),true));
        Assert.False(FeatureAccessService.ShowButton(new(false,"disabled"),false));
    }
    [Theory]
    [InlineData("panel:123:nav:clubadmin",Feature.BookClub)]
    [InlineData("panel:123:modal:clubadmin.wydarzenie",Feature.BookClub)]
    [InlineData("panel:123:vote:old-1",Feature.BookClub)]
    [InlineData("panel:123:ux:confirm.clubadmin.reset-old",Feature.BookClub)]
    [InlineData("panel:123:modal:ux.date.round-old.20270101",Feature.BookClub)]
    [InlineData("panel:123:modal:ux.search.club",Feature.BookClub)]
    [InlineData("panel:123:ux:bookedit.5.status",Feature.Library)]
    [InlineData("panel:123:modal:ux.import",Feature.Library)]
    [InlineData("panel:123:modal:ux.date.reschedule-5.20270101",Feature.Reminders)]
    [InlineData("panel:123:ux:remremove.5",Feature.Reminders)]
    public void OldPanelActionsAreChecked(string id,Feature feature)=>Assert.Equal(feature,FeatureAccessService.PanelComponent(id));
    [Theory]
    [InlineData("pickbook.buddy.0.0",Feature.BuddyRead)]
    [InlineData("confirmed.board.1",Feature.Bingo)]
    [InlineData("privacy.stats.1",Feature.CommunityStatistics)]
    [InlineData("readerpage.1.0",Feature.ReaderProfile)]
    [InlineData("startbook.2",Feature.RandomTbr)]
    [InlineData("contestrem.id",Feature.LiteraryContests)]
    public void SocialActionsAreChecked(string id,Feature feature)=>Assert.Equal(feature,FeatureAccessService.SocialAction(id.Split('.')));
    [Fact]
    public void PrivacyRevocationAndErasureRemainAccessible()
    {
        Assert.Null(FeatureAccessService.SocialAction(["privacy","stats","0"]));
        Assert.Null(FeatureAccessService.SocialAction(["privacy","profile","0"]));
        Assert.Null(FeatureAccessService.SocialAction(["eraseyes"]));
        Assert.Throws<ArgumentException>(()=>FeatureAccessService.SocialAction(["unknown"]));
    }
    [Fact]
    public async Task PoliciesPersistAndRemainIsolatedAcrossStores()
    {
        var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try{
            var a=new CommunityStore(Path.Combine(dir,"a.json"));var b=new CommunityStore(Path.Combine(dir,"b.json"));
            await a.ChangeAsync(d=>{d.Access.LevelRoles[10]=21;d.Access.Minimum[Feature.Library]=21;d.Access.ClubRoleId=90;return true;});
            var detached=a.ReadAccess();detached.ClubRoleId=0;detached.LevelRoles.Clear();
            Assert.Equal(90UL,a.ReadAccess().ClubRoleId);
            Assert.Equal(0UL,b.ReadAccess().ClubRoleId);
            await a.ChangeSocialAsync(d=>true);
            var reload=new CommunityStore(Path.Combine(dir,"a.json"));
            Assert.True(FeatureAccessService.Evaluate(reload.ReadAccess(),Feature.Library,new ulong[]{10}).Allowed);
            Assert.Equal(90UL,reload.ReadAccess().ClubRoleId);
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
}
