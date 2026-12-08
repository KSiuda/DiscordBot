using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Infrastructure.Persistence;
public sealed class SocialPartitionTests
{
    [Fact]
    public void ChangesSerializeOnlyAffectedAggregate()
    {
        var d = new SocialData();
        for (ulong i = 1; i <= 2500; i++)
            d.Profiles[i] = new(ShareStats: true);
        d.Boards.Add(new(1, "Bingo", ["category"], new(2026, 1, 1), new(2026, 12, 31)));
        d.Buddies.Add(new(2, 1, "Title", "Author", 42));
        d.BuddyMembers.Add(new(2, 1));
        var next = d.Snapshot();
        next.BuddyMembers[0] = next.BuddyMembers[0] with
        {
            Progress = 50
        };
        Assert.Equal("buddy", Assert.Single(SocialPartitions.Changed(d, next)).Key);
        Assert.Empty(SocialPartitions.Changed(d, d.Snapshot()));
        next.BingoEntries.Add(new(1, 1, 0, 1, "Title", "Author", null));
        Assert.Equal("buddy", Assert.Single(SocialPartitions.Changed(d, next)).Key);
        var parts = SocialPartitions.Encode(d);
        foreach (var part in SocialPartitions.Changed(d, next))
            parts[part.Key] = part.Value;
        var restored = SocialPartitions.Decode(parts);
        Assert.Equal(2500, restored.Profiles.Count);
        Assert.Equal(50, restored.BuddyMembers.Single().Progress);
        Assert.Equal("category", restored.Boards.Single().Categories.Single());
        Assert.Empty(restored.BingoEntries);
        parts.Remove("profiles");
        Assert.Throws<InvalidDataException>(() => SocialPartitions.Decode(parts));
    }
}
