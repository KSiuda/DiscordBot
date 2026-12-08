using System.Reflection;
using OazaBot.Features.Bingo.Interactions;
using OazaBot.Features.BuddyRead.Interactions;
using OazaBot.Features.Challenges.Interactions;
using OazaBot.Features.Library;
using OazaBot.Features.NextRead.Interactions;
using OazaBot.Features.ReadingEvents.Interactions;
using OazaBot.Infrastructure;
using Xunit;

public sealed class SocialArchitectureTests
{
    public static IEnumerable<object[]> Panels()
    {
        yield return [typeof(BingoPanel)];
        yield return [typeof(BuddyReadPanel)];
        yield return [typeof(ChallengePanel)];
        yield return [typeof(NextReadPanel)];
        yield return [typeof(ReadingSessionPanel)];
        yield return [typeof(ReadingJournalPanel)];
        yield return [typeof(ReadingChroniclePanel)];
    }

    [Theory]
    [MemberData(nameof(Panels))]
    public void PanelsAreComposedWithoutRouterOrPeerDependencies(Type panel)
    {
        Assert.True(panel.IsSealed);
        Assert.Equal(typeof(object), panel.BaseType);
        var fields = typeof(SocialFeature).GetFields(BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.Single(fields, field => field.FieldType == panel);
        var dependencies = panel.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .SelectMany(constructor => constructor.GetParameters()).Select(parameter => parameter.ParameterType);
        Assert.DoesNotContain(dependencies, dependency => dependency == typeof(SocialFeature) || Panels().Any(row => (Type)row[0] == dependency));
    }

    [Fact]
    public void ChronicleAndChallengesUseSharedCacheContract()
    {
        var fields = typeof(SocialFeature).GetFields(BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.Single(fields, field => field.FieldType == typeof(ReadingTotalsCache));
        foreach (var panel in new[] { typeof(ReadingChroniclePanel), typeof(ChallengePanel) })
        {
            var parameters = panel.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .SelectMany(constructor => constructor.GetParameters());
            Assert.Single(parameters, parameter => parameter.ParameterType == typeof(ReadingTotalsCache));
        }
    }
}
