using Discord.WebSocket;
using Microsoft.Extensions.Logging.Abstractions;
using OazaBot.Features.Reminders;
using OazaBot.Infrastructure;
using Xunit;

public sealed class ReminderFeatureTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PrivateListsAndCancellationRespectOwnershipAndChannelScope()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            using var client = new DiscordSocketClient();
            var feature = new ReminderFeature(client, new BotSettings("unused", 1), store, NullLogger.Instance, null, null);
            await feature.AddAsync(7, 0, Now, "Private first", 0);
            await feature.AddAsync(8, 0, Now, "Private second", 0);
            await feature.AddAsync(7, 42, Now, "Channel reminder", 1440);

            var personal = feature.List(7, false);
            Assert.Contains("Private first", personal);
            Assert.DoesNotContain("Private second", personal);
            Assert.DoesNotContain("Channel reminder", personal);
            var group = feature.List(7, true);
            Assert.Contains("Channel reminder", group);
            Assert.DoesNotContain("Private", group);

            var reminders = store.Read(d => d.Reminders);
            var privateId = reminders.Single(r => r.Owner == 8).Id;
            var channelId = reminders.Single(r => r.Channel != 0).Id;
            Assert.Equal("Nie znaleziono przypomnienia.", await feature.CancelAsync(7, privateId, true));
            Assert.Equal("Nie znaleziono przypomnienia.", await feature.CancelAsync(7, channelId, false));
            Assert.Equal("Anulowano.", await feature.CancelAsync(7, channelId, true));
            Assert.Equal("Anulowano.", await feature.CancelAsync(8, privateId, false));
            Assert.Single(store.Read(d => d.Reminders));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task MissingGuildBeforeReservationRetainsOccurrenceForBoundedRetry()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            using var client = new DiscordSocketClient();
            var feature = new ReminderFeature(client, new BotSettings("unused", 1), store, NullLogger.Instance, null, null);
            await feature.AddAsync(7, 0, Now, "Read", 0);

            await feature.DeliverDueAsync(Now, CancellationToken.None);
            var first = Assert.Single(store.Read(d => d.Reminders));
            Assert.Equal(1, first.Attempts);
            Assert.Equal(Now.AddMinutes(5), first.Due);
            Assert.Empty(store.Read(d => d.ReminderDeliveries));

            await feature.DeliverDueAsync(Now.AddMinutes(5), CancellationToken.None);
            var second = Assert.Single(store.Read(d => d.Reminders));
            Assert.Equal(2, second.Attempts);
            Assert.Equal(Now.AddMinutes(10), second.Due);

            await feature.DeliverDueAsync(Now.AddMinutes(10), CancellationToken.None);
            Assert.Empty(store.Read(d => d.Reminders));
            Assert.Empty(store.Read(d => d.ReminderDeliveries));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ExpirationCleanupKeepsUnexpiredDmActions()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            using var client = new DiscordSocketClient();
            var feature = new ReminderFeature(client, new BotSettings("unused", 1), store, NullLogger.Instance, null, null);
            await store.ChangeAsync(d =>
            {
                d.ReminderDeliveries.Add(new ReminderDelivery(1, 7, "Expired", Now));
                d.ReminderDeliveries.Add(new ReminderDelivery(2, 7, "Active", Now.AddMinutes(1)));
                d.NextId = 3;
                return true;
            });

            await feature.RemoveExpiredDeliveriesAsync(Now);

            var remaining = Assert.Single(store.Read(d => d.ReminderDeliveries));
            Assert.Equal(2, remaining.Id);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
