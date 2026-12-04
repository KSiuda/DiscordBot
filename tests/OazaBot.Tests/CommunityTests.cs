using OazaBot.Infrastructure;
using Xunit;
public sealed class CommunityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
    private string PathToData => Path.Combine(_dir,"community.json");
    [Theory]
    [InlineData(60,true)]
    [InlineData(1440,true)]
    [InlineData(4320,true)]
    [InlineData(10080,true)]
    [InlineData(42,false)]
    public void ArchiveValidation(int value,bool expected)=>Assert.Equal(expected,CommunityRules.ValidArchive(value));
    [Fact] public void ThreadTemplateIsSafeLength()
    {
        Assert.Equal("Czytelnik na recenzje",CommunityRules.ThreadName("{user} na {channel}","Czytelnik","recenzje"));
        Assert.Equal(100,CommunityRules.ThreadName(new string('a',120),"u","c").Length);
    }
    [Fact] public void StoreSurvivesRestartAndRollsBackOnFailure()
    {
        var s=new CommunityStore(PathToData);
        s.Change(d=>d.Threads[1]=new ThreadSettings("Test {user}",60,"Witaj"));
        Assert.Throws<ArgumentException>(()=>s.Change<bool>(d=>{d.Threads.Clear();throw new ArgumentException();}));
        var loaded=new CommunityStore(PathToData);
        Assert.Equal(60,loaded.Read(d=>d.Threads[1].ArchiveMinutes));
        var snapshot=loaded.Read(d=>d.Threads);snapshot.Clear();
        Assert.Single(loaded.Read(d=>d.Threads));
    }
    [Fact] public async Task ConcurrentWritesAreNotLost()
    {
        var s=new CommunityStore(PathToData);
        await Task.WhenAll(Enumerable.Range(1,30).Select(i=>Task.Run(()=>s.Change(d=>d.Roles.Add((ulong)i)))));
        Assert.Equal(30,new CommunityStore(PathToData).Read(d=>d.Roles.Count));
    }
    [Fact] public void RemindersBelongToTheirOwner()
    {
        var d=new CommunityData();var id=CommunityRules.AddReminder(d,1,0,DateTimeOffset.UtcNow,"test");
        Assert.False(CommunityRules.CancelReminder(d,id,2,false));
        Assert.False(CommunityRules.CancelReminder(d,id,2,true));
        Assert.True(CommunityRules.CancelReminder(d,id,1,false));
    }
    [Fact] public void VoteIsSingleAndCanBeChanged()
    {
        var d=new CommunityData();d.Proposals.Add(new Proposal(1,1,"A","B"));d.Proposals.Add(new Proposal(2,2,"C","D"));
        Assert.False(CommunityRules.Vote(d,1,1));d.VotingOpen=true;
        Assert.False(CommunityRules.Vote(d,1,99));Assert.True(CommunityRules.Vote(d,1,1));
        Assert.True(CommunityRules.Vote(d,1,2));Assert.Single(d.Votes);Assert.Equal(2,d.Votes[1]);
    }
    [Fact] public void DailyUsesLocalDayAndTime()
    {
        var d=new DailySettings(1,"10:00");
        var morning=new DateTimeOffset(2026,12,4,9,59,0,TimeSpan.FromHours(1));
        Assert.False(CommunityRules.DailyDue(d,morning));
        Assert.True(CommunityRules.DailyDue(d,morning.AddMinutes(1)));
        Assert.False(CommunityRules.DailyDue(d with {LastDate="2026-12-04"},morning.AddHours(1)));
    }
    [Fact] public void StatisticsOnlyIncludeOwnersBooksAndYear()
    {
        var d=new CommunityData();var now=new DateTimeOffset(2026,12,4,12,0,0,TimeSpan.Zero);
        d.Books.AddRange([new Book(1,1,"A","B",200,now),new Book(2,2,"C","D",100,now),new Book(3,1,"E","F",50,now.AddYears(-1))]);
        Assert.Equal((1,200L),CommunityRules.Stats(d,1,2026));
    }
    public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
}