using OazaBot.Infrastructure;
using OazaBot.Infrastructure.Persistence;
using Xunit;
using OazaBot.Features.NextRead;

public sealed class NextReadTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 5, 0, 0, TimeSpan.Zero);
    private static Book Book(int id, ulong owner = 1, string status = "planowana") => new(id, owner, "Title " + id, "Author", 100, Now, status);
    private static CommunityData Ready()
    {
        var d = new CommunityData();
        d.Integrations.Set(IntegrationSlot.NextRead, 10);
        d.Integrations.Club = new(NextReadVoting: true);
        return d;
    }
    [Fact]
    public void CreationRequiresOptInMappingAndOwnPlannedBooks()
    {
        var d = Ready();
        Assert.Throws<ArgumentException>(() => NextReadRules.Create(d, 1, 11, [Book(1), Book(2)], Now));
        Assert.Throws<ArgumentException>(() => NextReadRules.Create(d, 1, 10, [Book(1), Book(2, 2)], Now));
        Assert.Throws<ArgumentException>(() => NextReadRules.Create(d, 1, 10, [Book(1), Book(2, status: "czytana")], Now));
        var id = NextReadRules.Create(d, 1, 10, [Book(1), Book(2)], Now);
        Assert.Equal(Now.AddHours(48), NextReadRules.Find(d.Social, id).Deadline);
        Assert.Throws<ArgumentException>(() => NextReadRules.Create(d, 1, 10, [Book(1), Book(2)], Now));
    }
    [Fact]
    public void VotesReplaceWithdrawAndRejectOwnerOrExpiredPoll()
    {
        var d = Ready();
        var id = NextReadRules.Create(d, 1, 10, [Book(1), Book(2)], Now);
        var p = NextReadRules.Find(d.Social, id);
        Assert.Throws<ArgumentException>(() => NextReadRules.Vote(d, id, 1, 1, Now));
        NextReadRules.Vote(d, id, 2, 1, Now);
        NextReadRules.Vote(d, id, 2, 2, Now);
        Assert.Single(p.Votes);
        Assert.Equal(2, p.Votes[2]);
        Assert.Empty(NextReadRules.Winners(p, Now));
        NextReadRules.Vote(d, id, 3, 1, Now);
        Assert.Equal(new[] { 1, 2 }, NextReadRules.Winners(p, Now.AddHours(48)));
        NextReadRules.Vote(d, id, 3, null, Now);
        Assert.Equal(new[] { 2 }, NextReadRules.Winners(p, Now.AddHours(48)));
        Assert.Throws<ArgumentException>(() => NextReadRules.Vote(d, id, 3, 1, Now.AddHours(48)));
        Assert.Throws<ArgumentException>(() => NextReadRules.Close(d, id, 2, true));
    }
    [Fact]
    public void SnapshotsPartitionsAndErasurePreserveIsolation()
    {
        var d = Ready();
        var id = NextReadRules.Create(d, 1, 10, [Book(1), Book(2)], Now);
        NextReadRules.Vote(d, id, 2, 1, Now);
        var copy = d.Snapshot();
        NextReadRules.Find(copy.Social, id).Votes.Clear();
        Assert.Single(NextReadRules.Find(d.Social, id).Votes);
        var parts = SocialPartitions.Encode(d.Social);
        Assert.Single(SocialPartitions.Decode(parts).NextReadPolls);
        parts.Remove("nextread");
        Assert.Empty(SocialPartitions.Decode(parts).NextReadPolls);
        Assert.True(SocialPartitions.Changed(new(), d.Social).ContainsKey("nextread"));
        PersonalDataRules.Erase(d, 2, PersonalDataCategories.Library);
        Assert.Empty(NextReadRules.Find(d.Social, id).Votes);
        PersonalDataRules.Erase(d, 1, PersonalDataCategories.Library);
        Assert.Empty(d.Social.NextReadPolls);
        Assert.Equal(Feature.Library, FeatureAccessService.SocialAction(["nextvote"]));
    }
}
