using Discord.WebSocket;
using Microsoft.Extensions.Logging.Abstractions;
using OazaBot.Features.DailyQuestions;
using OazaBot.Infrastructure;
using Xunit;

public sealed class DailyQuestionFeatureTests
{
    [Fact]
    public async Task ReconfigurationPreservesPublicationHistoryAndDisableKeepsQuestionPool()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            using var client = new DiscordSocketClient();
            var feature = new DailyQuestionFeature(client, new BotSettings("unused", 1), store, NullLogger.Instance);
            await feature.AddAsync(7, "First");
            await feature.ConfigureAsync(7, 42, "10:00");
            var snapshot = store.DailySchedule();
            var local = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.FromHours(1));
            Assert.Equal("First", await store.ChangeAsync(d => CommunityRules.ReserveDailyQuestion(d, snapshot.Settings!, snapshot.Questions, snapshot.Next, local, manual: false)));

            await feature.ConfigureAsync(7, 43, "11:00");
            var changed = store.DailySchedule();
            Assert.Equal(43UL, changed.Settings!.Channel);
            Assert.Equal("11:00", changed.Settings.Time);
            Assert.Equal("2026-12-08", changed.Settings.LastDate);
            Assert.Equal(1L, changed.Settings.PublicationRevision);
            Assert.False(CommunityRules.DailyDue(changed.Settings, local));

            await feature.DisableAsync(7);
            Assert.Null(store.DailySchedule().Settings);
            Assert.Equal("1. First", feature.List());
            Assert.Equal(4, store.RecentAccessAudit().Length);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RemovingQuestionResetsCursorAndMissingQuestionDoesNotRecordAudit()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            using var client = new DiscordSocketClient();
            var feature = new DailyQuestionFeature(client, new BotSettings("unused", 1), store, NullLogger.Instance);
            await feature.AddAsync(7, "First");
            await feature.AddAsync(7, "Second");
            await store.ChangeAsync(d => d.NextQuestion = 1);

            Assert.Equal("Nie znaleziono.", await feature.RemoveAsync(7, 3));
            Assert.Equal(2, store.RecentAccessAudit().Length);
            Assert.Equal(1, store.DailySchedule().Next);

            Assert.Equal("Usunięto.", await feature.RemoveAsync(7, 1));
            Assert.Equal(0, store.DailySchedule().Next);
            Assert.Equal("1. Second", feature.List());
            Assert.Equal(3, store.RecentAccessAudit().Length);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
