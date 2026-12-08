using Discord.WebSocket;
using Microsoft.Extensions.Logging.Abstractions;
using OazaBot.Features.BookClub;
using OazaBot.Infrastructure;
using Xunit;

public sealed class BookClubFeatureTests
{
    [Fact]
    public async Task ExpiredVotingClosesOnceAndRetainsResults()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            using var client = new DiscordSocketClient();
            var feature = new BookClubFeature(client, new BotSettings("unused", 1), store, NullLogger.Instance, null, null);
            var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
            await store.ChangeAsync(d =>
            {
                d.Proposals.AddRange([new(1, 7, "First", "Author"), new(2, 8, "Second", "Author")]);
                d.NextId = 3;
                ClubLifecycle.Open(d, "December", now.AddMinutes(1));
                d.Votes[7] = 1;
                d.ClubSubscribers.Add(7);
                d.ClubPending[7] = new(d.RoundId, 7, 0, now);
                return true;
            });

            await feature.CloseExpiredVotingAsync(now);
            Assert.True(store.Read(d => d.VotingOpen));
            Assert.Empty(store.Read(d => d.ClubHistory));

            await feature.CloseExpiredVotingAsync(now.AddMinutes(1));
            await feature.CloseExpiredVotingAsync(now.AddMinutes(2));
            var state = store.Read(d => d);
            Assert.False(state.VotingOpen);
            Assert.Null(state.VotingDeadline);
            Assert.Equal(ClubPhase.Results, ClubLifecycle.Phase(state));
            Assert.Empty(state.ClubPending);
            var result = Assert.Single(state.ClubHistory);
            Assert.Equal(now.AddMinutes(1), result.Closed);
            Assert.Equal(1, result.Counts[1]);
            Assert.Equal(0, result.Counts[2]);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
