using OazaBot.Infrastructure;
using Xunit;
public sealed class PersonalOperationGateTests
{
    [Fact]
    public void ErasureExcludesConcurrentInteractionsAndOtherErasureButNotOtherReaders()
    {
        var gate = new PersonalOperationGate();
        using (var first = gate.TryEnter(1)!)
        {
            Assert.Null(gate.TryErase(1));
            using (var second = gate.TryEnter(1)!)
            {
                Assert.Null(gate.TryErase(1, true));
            }
            using (var erase = gate.TryErase(1, true)!)
            {
                Assert.NotNull(erase);
                Assert.Null(gate.TryEnter(1));
                Assert.Null(gate.TryErase(1, true));
                using var other = gate.TryEnter(2);
                Assert.NotNull(other);
            }
            using var next = gate.TryEnter(1);
            Assert.NotNull(next);
        }
        using var web = gate.TryErase(1);
        Assert.NotNull(web);
        Assert.Null(gate.TryEnter(1));
    }
    [Fact]
    public async Task CutoffPersistsAndRejectsOldPanelsWithoutAffectingOtherOwners()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "a.json");
            var store = new CommunityStore(path);
            ulong Id(DateTimeOffset t) => (ulong)(t.ToUnixTimeMilliseconds() - 1420070400000) << 22;
            var old = Id(DateTimeOffset.UtcNow.AddDays(-1));
            var fresh = Id(DateTimeOffset.UtcNow.AddMinutes(1));
            Assert.True(store.AllowsPersonalInteraction(1, null));
            await store.ErasePersonalDataAsync(1, PersonalDataCategories.All);
            var reopened = new CommunityStore(path);
            Assert.False(reopened.AllowsPersonalInteraction(1, old));
            Assert.False(reopened.AllowsPersonalInteraction(1, null));
            Assert.True(reopened.AllowsPersonalInteraction(1, fresh));
            Assert.True(reopened.AllowsPersonalInteraction(2, old));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
