using OazaBot.Infrastructure;
using Xunit;

public sealed class ClubArchiveTests
{
    private static readonly DateTimeOffset Now=new(2026,12,5,12,0,0,TimeSpan.Zero);
    private static CommunityData Data()=>new(){CurrentClubBook=new(1,10,"Selected","Author"),Meeting=new(99,1,Now.AddDays(-7))};
    [Fact]
    public void CaptureRequiresBothOptionsAndArchivesActualSelectedReading()
    {
        var d=Data();d.ClubHistory.Add(new("Round",Now.AddDays(-20),[new(1,10,"Selected","Author"),new(2,20,"Most votes","Author")],new(){{1,2},{2,5}}));
        Assert.False(ClubArchiveRules.Capture(d,Now));
        d.Integrations.Club=new(ReadingArchive:true);
        Assert.False(ClubArchiveRules.Capture(d,Now));
        d.Integrations.Club=new(ReadingArchive:true,AutoArchiveReading:true);
        Assert.True(ClubArchiveRules.Capture(d,Now));
        var entry=Assert.Single(d.ReadingArchive);
        Assert.Equal("Selected",entry.Title);
        Assert.Equal(new DateOnly(2026,11,1),entry.Month);
        Assert.Equal(2,entry.VotesForBook);Assert.Equal(7,entry.VotesTotal);
        Assert.Equal(99UL,entry.EventId);
        Assert.False(ClubArchiveRules.Capture(d,Now));
        var snapshot=d.Snapshot();snapshot.ReadingArchive.Clear();Assert.Single(d.ReadingArchive);
        PersonalDataRules.Erase(d,10,PersonalDataCategories.Club);
        Assert.Equal(entry,Assert.Single(d.ReadingArchive));
    }
    [Fact]
    public void HistoricalImportDoesNotInventVotesOrMeeting()
    {
        var d=Data();
        Assert.Throws<ArgumentException>(()=>ClubArchiveRules.Import(d,"Old","Author","2020-12",null));
        d.Integrations.Club=new(ReadingArchive:true);
        var e=ClubArchiveRules.Import(d,"Old","Author","2020-12",null);
        Assert.Null(e.SourceBookId);Assert.Null(e.Meeting);Assert.Null(e.VotesTotal);Assert.Equal(0UL,e.EventId);
        Assert.Throws<ArgumentException>(()=>ClubArchiveRules.Import(d," OLD ","author","2020-12",null));
        Assert.Throws<ArgumentException>(()=>ClubArchiveRules.Import(d,"Other","Author","2020-13",null));
        Assert.Throws<ArgumentException>(()=>ClubArchiveRules.Import(d,"Other","Author","9999-12",null));
        Assert.Throws<ArgumentException>(()=>ClubArchiveRules.Import(d,"Other","Author","2020-12","http://example.org/cover.jpg"));
        var embed=ClubArchiveRules.Render(e,1,1,1);Assert.Equal("Old",embed.Title);
        Assert.DoesNotContain(embed.Fields,x=>x.Name=="Głosy w rundzie");
    }
    [Fact]
    public async Task ArchivePersistsAndDoesNotMutateLegacyVotingHistory()
    {
        var root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try{
            var path=Path.Combine(root,"state.json");var store=new CommunityStore(path);
            await store.ChangeAsync(d=>{
                d.Integrations.Club=new(ReadingArchive:true,AutoArchiveReading:true);
                d.CurrentClubBook=new(1,10,"Current","Author");
                d.Meeting=new(99,1,Now.AddDays(-7));
                d.Phase=ClubPhase.Results;d.Proposals.Add(new(2,20,"Next","Author"));
                ClubLifecycle.SelectBook(d,2);
                return true;
            });
            var reopened=new CommunityStore(path);
            Assert.Equal("Current",Assert.Single(reopened.Read(d=>d.ReadingArchive)).Title);
            Assert.Equal("Next",reopened.Read(d=>d.CurrentClubBook!.Title));
            Assert.Empty(reopened.Read(d=>d.ClubHistory));
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact]
    public void ArchiveControlsAreScopedToClub()
    {
        var op=FeatureAccessService.PanelAccess("panel:123:ux:archive.0");
        Assert.True(op.Known);Assert.Equal(Feature.BookClub,op.Feature);Assert.False(op.AdminOnly);
        var admin=FeatureAccessService.PanelAccess("panel:123:modal:clubadmin.archiwum-dodaj");
        Assert.True(admin.Known);Assert.True(admin.AdminOnly);Assert.Equal(Feature.BookClub,admin.Feature);
    }
}
