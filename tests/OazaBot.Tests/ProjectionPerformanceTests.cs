using OazaBot.Infrastructure;
using Xunit;
public sealed class ProjectionPerformanceTests
{
    [Fact]
    public async Task HotPathProjectionsAvoidUnrelatedGuildCopies()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(dir, "a.json"));
            var now = DateTimeOffset.UtcNow;
            await store.ChangeSocialAsync(d =>
            {
                for (ulong owner = 1; owner <= 2500; owner++)
                {
                    d.Social.Profiles[owner] = new(ShareStats: true, Bio: "test");
                    for (int j = 0; j < 10; j++)
                        d.Reminders.Add(new(d.NextId++, owner, 0, now.AddMinutes(j), "test"));
                }
                d.Access.Set(Feature.Reminders, AccessMode.Everyone);
                return true;
            });
            var first = store.DueReminders(now, 50).First();
            Assert.True(store.ReminderCurrent(first));
            Assert.Equal(2500, store.StatsOwners().Count);
            Assert.Equal(50, store.DueReminders(now, 50).Length);
            Assert.Null(store.FindReminder(2, first.Id, false));
            Assert.Equal(first, store.FindReminder(first.Owner, first.Id, false));
            Assert.Throws<ArgumentException>(() => store.ReadPublicProfile(1));
            _ = store.Read(d => d.Reminders.Any(r => r == first));
            _ = store.ReminderCurrent(first);
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                if (!store.Read(d => d.Reminders.Any(r => r == first)))
                    throw new Exception("missing");
            }
            long legacy = GC.GetAllocatedBytesForCurrentThread() - start;
            start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                if (!store.ReminderCurrent(first))
                    throw new Exception("missing");
            }
            long projected = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.True(projected * 10 < legacy, $"legacy={legacy} projected={projected}");
            var owners = store.StatsOwners();
            owners.Clear();
            Assert.Equal(2500, store.StatsOwners().Count);
            await store.ChangeAccessAsync(1, p => p.Set(Feature.Reminders, AccessMode.Disabled));
            Assert.Empty(store.DueReminders(now, 50));
            Assert.False(store.ReminderCurrent(first));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
