using OazaBot.Infrastructure;
using Xunit;

public sealed class ReminderReservationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CommittedDmReservationSurvivesRestartWithoutSecondSendAttempt()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "state.json");
            var store = new CommunityStore(path);
            await store.ChangeAsync(data => CommunityRules.AddReminder(data, 7, 0, Now, "Read", readingSessionId: "session"));
            var expected = Assert.Single(store.DueReminders(Now, 50));

            var reservation = await store.ChangeAsync(data => CommunityRules.ReserveReminder(data, expected, Now, "session"));
            Assert.NotNull(reservation);

            // Simulate process loss after reservation, including an unknown send outcome.
            var reopened = new CommunityStore(path);
            Assert.Empty(reopened.DueReminders(Now, 50));
            Assert.Null(await reopened.ChangeAsync(data => CommunityRules.ReserveReminder(data, expected, Now, "session")));
            var delivery = Assert.Single(reopened.Read(data => data.ReminderDeliveries));
            Assert.Equal(reservation.DeliveryId, delivery.Id);
            Assert.Equal(7UL, delivery.Owner);
            Assert.Equal("Read", delivery.Text);
            Assert.Equal("session", delivery.ReadingSessionId);
            Assert.Equal(Now.AddDays(7), delivery.Expires);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void RecurringChannelReminderAdvancesExactlyOnceWithoutDmAction()
    {
        var data = new CommunityData();
        CommunityRules.AddReminder(data, 7, 42, Now, "Read", 1440);
        var expected = Assert.Single(data.Reminders);
        var reservation = CommunityRules.ReserveReminder(data, expected, Now, null);

        Assert.NotNull(reservation);
        Assert.Equal(0, reservation.DeliveryId);
        Assert.Empty(data.ReminderDeliveries);
        var next = Assert.Single(data.Reminders);
        Assert.Equal(expected.Id, next.Id);
        Assert.Equal(Now.AddDays(1), next.Due);
        Assert.Equal(0, next.Attempts);
        Assert.Null(CommunityRules.ReserveReminder(data, expected, Now, null));
        Assert.Equal(next, Assert.Single(data.Reminders));
    }

    [Fact]
    public void CanceledOrRescheduledOccurrenceCannotBeReserved()
    {
        var data = new CommunityData();
        CommunityRules.AddReminder(data, 7, 0, Now, "Read");
        var expected = Assert.Single(data.Reminders);
        data.Reminders[0] = CommunityRules.Reschedule(expected, Now.AddHours(1));

        Assert.Null(CommunityRules.ReserveReminder(data, expected, Now, null));
        Assert.Null(CommunityRules.ReserveReminder(data, data.Reminders[0], Now, null));
        data.Reminders.Clear();
        Assert.Null(CommunityRules.ReserveReminder(data, expected, Now, null));
        Assert.Empty(data.ReminderDeliveries);
    }

    [Fact]
    public async Task ConcurrentReservationsProduceOnlyOneDelivery()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            await store.ChangeAsync(data => CommunityRules.AddReminder(data, 7, 0, Now, "Read"));
            var expected = Assert.Single(store.DueReminders(Now, 50));
            var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
                store.ChangeAsync(data => CommunityRules.ReserveReminder(data, expected, Now, null))));

            Assert.Single(results, result => result is not null);
            Assert.Single(store.Read(data => data.ReminderDeliveries));
            Assert.Empty(store.DueReminders(Now, 50));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
