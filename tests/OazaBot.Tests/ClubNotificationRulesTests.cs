using OazaBot.Features.BookClub;
using OazaBot.Infrastructure;
using Xunit;

public sealed class ClubNotificationRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static CommunityData OpenRound()
    {
        var data = new CommunityData { RoundId = "current", VotingOpen = true };
        data.Integrations.Club = new(ClubDm: true);
        return data;
    }

    [Fact]
    public void EnqueueKeepsCurrentRetryAndSkipsAlreadyNotifiedSubscribers()
    {
        var data = OpenRound();
        data.ClubSubscribers.UnionWith([7UL, 8UL, 9UL, 10UL]);
        var retry = new ClubNotification("current", 7, 1, Now.AddMinutes(1));
        data.ClubPending[7] = retry;
        data.ClubNotified[8] = "current";
        data.ClubPending[9] = new("old", 9, 2, Now);

        Assert.False(ClubNotificationRules.Enqueue(data, "old", Now));
        Assert.True(ClubNotificationRules.Enqueue(data, "current", Now));
        Assert.Equal(retry, data.ClubPending[7]);
        Assert.False(data.ClubPending.ContainsKey(8));
        Assert.Equal(new ClubNotification("current", 9, 0, Now), data.ClubPending[9]);
        Assert.Equal(new ClubNotification("current", 10, 0, Now), data.ClubPending[10]);
    }

    [Fact]
    public void FailedAttemptsUseExistingBackoffAndStopAfterThirdAttempt()
    {
        var data = OpenRound();
        var job = new ClubNotification("current", 7, 0, Now);
        data.ClubPending[7] = job;

        Assert.True(ClubNotificationRules.CompleteAttempt(data, job, false, false, Now));
        var retry = data.ClubPending[7];
        Assert.Equal(1, retry.Attempts);
        Assert.Equal(Now.AddMinutes(1), retry.Due);
        Assert.False(ClubNotificationRules.CompleteAttempt(data, job, true, false, Now));
        Assert.Equal(retry, data.ClubPending[7]);

        Assert.True(ClubNotificationRules.CompleteAttempt(data, retry, false, false, retry.Due));
        var last = data.ClubPending[7];
        Assert.Equal(2, last.Attempts);
        Assert.Equal(Now.AddMinutes(6), last.Due);
        Assert.True(ClubNotificationRules.CompleteAttempt(data, last, false, false, last.Due));
        Assert.Empty(data.ClubPending);
        Assert.Equal("current", data.ClubNotified[7]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void SuccessfulOrIneligibleDeliveryCompletesJobWithoutRetry(bool sent, bool memberMissing)
    {
        var data = OpenRound();
        var job = new ClubNotification("current", 7, 0, Now);
        data.ClubPending[7] = job;
        Assert.True(ClubNotificationRules.CompleteAttempt(data, job, sent, memberMissing, Now));
        Assert.Empty(data.ClubPending);
        Assert.Equal("current", data.ClubNotified[7]);
    }

    [Fact]
    public void DisabledNotificationsDoNotEnqueueAndRemovedJobsAreNotRecreated()
    {
        var data = OpenRound();
        data.ClubSubscribers.Add(7);
        data.Integrations.Club = new(ClubDm: false);
        Assert.False(ClubNotificationRules.Enqueue(data, "current", Now));
        var removed = new ClubNotification("current", 7, 0, Now);
        Assert.False(ClubNotificationRules.CompleteAttempt(data, removed, true, false, Now));
        Assert.Empty(data.ClubPending);
        Assert.Empty(data.ClubNotified);
    }
}
