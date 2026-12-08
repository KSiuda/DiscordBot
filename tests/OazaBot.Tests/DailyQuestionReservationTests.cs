using OazaBot.Infrastructure;
using Xunit;

public sealed class DailyQuestionReservationTests
{
    private static readonly DateTimeOffset Local = new(2026, 12, 8, 12, 0, 0, TimeSpan.FromHours(1));

    private static CommunityData CreateData(params string[] questions) =>
        new()
        {
            Daily = new DailySettings(42, "10:00"),
            Questions = [.. questions]
        };

    [Fact]
    public void AutomaticPublicationReservesOnlyOncePerLocalDate()
    {
        var data = CreateData("First", "Second");
        var expected = data.Daily!;
        Assert.Null(CommunityRules.ReserveDailyQuestion(data, expected, ["First", "Second"], 0, Local.AddHours(-3), manual: false));

        Assert.Equal("First", CommunityRules.ReserveDailyQuestion(data, expected, ["First", "Second"], 0, Local, manual: false));
        Assert.False(CommunityRules.DailyDue(data.Daily!, Local));
        Assert.Null(CommunityRules.ReserveDailyQuestion(data, expected, ["First", "Second"], 0, Local, manual: false));
        Assert.Null(CommunityRules.ReserveDailyQuestion(data, data.Daily!, ["First", "Second"], 1, Local, manual: false));
        Assert.Equal("Second", CommunityRules.ReserveDailyQuestion(data, data.Daily!, ["First", "Second"], 1, Local.AddDays(1), manual: false));
    }

    [Fact]
    public void ManualPublicationSuppressesAutomaticPublicationButFreshManualRequestCanPublishAgain()
    {
        var data = CreateData("First", "Second");
        var expected = data.Daily!;
        var early = Local.AddHours(-3);

        Assert.Equal("First", CommunityRules.ReserveDailyQuestion(data, expected, ["First", "Second"], 0, early, manual: true));
        Assert.Null(CommunityRules.ReserveDailyQuestion(data, expected, ["First", "Second"], 0, Local, manual: false));
        Assert.Null(CommunityRules.ReserveDailyQuestion(data, data.Daily!, ["First", "Second"], 1, Local, manual: false));
        Assert.Equal("Second", CommunityRules.ReserveDailyQuestion(data, data.Daily!, ["First", "Second"], 1, Local, manual: true));
    }

    [Fact]
    public void SingleQuestionPoolRejectsStaleManualRequestEvenWhenCursorAndDateAreUnchanged()
    {
        var data = CreateData("Only");
        Assert.Equal("Only", CommunityRules.ReserveDailyQuestion(data, data.Daily!, ["Only"], 0, Local, manual: true));
        var previous = data.Daily!;
        Assert.Equal("Only", CommunityRules.ReserveDailyQuestion(data, previous, ["Only"], 1, Local, manual: true));

        Assert.Equal(1, data.NextQuestion);
        Assert.Equal(previous.LastDate, data.Daily!.LastDate);
        Assert.Null(CommunityRules.ReserveDailyQuestion(data, previous, ["Only"], 1, Local, manual: true));
    }

    [Fact]
    public void ChangedPoolOrScheduleInvalidatesTheReservation()
    {
        var data = CreateData("First", "Second");
        var expected = data.Daily!;
        data.Questions[0] = "Edited";
        Assert.Null(CommunityRules.ReserveDailyQuestion(data, expected, ["First", "Second"], 0, Local, manual: true));

        data.Daily = expected with
        {
            Channel = 43
        };
        Assert.Null(CommunityRules.ReserveDailyQuestion(data, expected, ["Edited", "Second"], 0, Local, manual: false));
        Assert.Equal(0, data.NextQuestion);
    }

    [Fact]
    public async Task ManualAndAutomaticReservationCompeteAtomicallyAndSurviveRestart()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "state.json");
            var store = new CommunityStore(path);
            await store.ChangeAsync(data =>
            {
                data.Daily = new DailySettings(42, "10:00");
                data.Questions.Add("First");
                data.Questions.Add("Second");
                return true;
            });
            var snapshot = store.DailySchedule();

            var results = await Task.WhenAll(
                store.ChangeAsync(data => CommunityRules.ReserveDailyQuestion(data, snapshot.Settings!, snapshot.Questions, snapshot.Next, Local, manual: true)),
                store.ChangeAsync(data => CommunityRules.ReserveDailyQuestion(data, snapshot.Settings!, snapshot.Questions, snapshot.Next, Local, manual: false)));

            Assert.Single(results, result => result == "First");
            var reopened = new CommunityStore(path);
            var persisted = reopened.DailySchedule();
            Assert.Equal(1, persisted.Next);
            Assert.Equal(1L, persisted.Settings!.PublicationRevision);
            Assert.Null(await reopened.ChangeAsync(data => CommunityRules.ReserveDailyQuestion(data, persisted.Settings, persisted.Questions, persisted.Next, Local, manual: false)));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
