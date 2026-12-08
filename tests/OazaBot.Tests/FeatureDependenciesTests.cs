using OazaBot.Infrastructure;
using OazaBot.Features.Library.Interactions;
using Xunit;

public sealed class FeatureDependenciesTests
{
    private static FeaturePolicy Off()
    {
        var p = new FeaturePolicy();
        foreach (var f in Enum.GetValues<Feature>())
            p.Set(f, AccessMode.Disabled);
        return p;
    }
    [Theory]
    [InlineData(Feature.BuddyRead)]
    [InlineData(Feature.Bingo)]
    [InlineData(Feature.Challenges)]
    [InlineData(Feature.RandomTbr)]
    public void FullDependenciesRequireBothRulesAndPreserveSettings(Feature feature)
    {
        var p = Off();
        p.Set(feature, AccessMode.Roles, [20]);
        p.Set(Feature.Library, AccessMode.Roles, [10]);
        Assert.False(FeatureAccessService.Evaluate(p, feature, new ulong[] { 10 }).Allowed);
        Assert.False(FeatureAccessService.Evaluate(p, feature, new ulong[] { 20 }).Allowed);
        Assert.True(FeatureAccessService.Evaluate(p, feature, new ulong[] { 10, 20 }).Allowed);
        p.Set(Feature.Library, AccessMode.Disabled);
        Assert.False(FeatureAccessService.Evaluate(p, feature, new ulong[] { 10, 20 }, true).Allowed);
        Assert.Equal(AccessMode.Roles, p.Mode(feature));
        p.Set(Feature.Library, AccessMode.Everyone);
        Assert.True(FeatureAccessService.Evaluate(p, feature, new ulong[] { 20 }).Allowed);
    }
    [Fact]
    public void AutoThreadsOnlyHidesReaderCommandsButPreservesAdministrationAndPrivacy()
    {
        var p = Off();
        var s = new ServerIntegrations();
        foreach (var name in new[] { "oaza", "pomoc", "spolecznosc", "biblioteczka", "ksiazki", "buddyread", "bingo", "wyzwania", "losuj-ksiazke", "klub", "profil", "konkursy", "statystyki-oazy", "szukaj-ksiazki", "przypomnienie", PanelFeature.LinkMessageCommand })
            Assert.Equal(CommandAudience.Hidden, FeatureDependencies.Audience(name, p, s));
        foreach (var name in new[] { "autothread", "administracja", "uprawnienia", "pytaniednia" })
            Assert.Equal(CommandAudience.Administration, FeatureDependencies.Audience(name, p, s));
        foreach (var name in new[] { "prywatnosc", "moje-dane" })
            Assert.Equal(CommandAudience.Members, FeatureDependencies.Audience(name, p, s));
        Assert.False(FeatureDependencies.Home(p, s, [], false, (_, _) => false));
    }
    [Fact]
    public void CommandsReflectPotentialRoleAccessAndIndependentFeatures()
    {
        var p = Off();
        var s = new ServerIntegrations();
        p.Set(Feature.Library, AccessMode.Administration);
        p.Set(Feature.BuddyRead, AccessMode.Everyone);
        Assert.Equal(CommandAudience.Administration, FeatureDependencies.Audience("buddyread", p, s));
        Assert.Equal(CommandAudience.Administration, FeatureDependencies.Audience("oaza", p, s));
        p.Set(Feature.Library, AccessMode.Roles, [10]);
        p.Set(Feature.BuddyRead, AccessMode.Roles, [20]);
        Assert.Equal(CommandAudience.Members, FeatureDependencies.Audience("buddyread", p, s));
        Assert.False(FeatureDependencies.Social(p, s, [20], false, (_, _) => false));
        p.Set(Feature.Library, AccessMode.Disabled);
        p.Set(Feature.BookClub, AccessMode.Roles, [90]);
        Assert.Equal(CommandAudience.Members, FeatureDependencies.Audience("szukaj-ksiazki", p, s));
        Assert.Equal(CommandAudience.Hidden, FeatureDependencies.Audience("biblioteczka", p, s));
        Assert.Equal(CommandAudience.Hidden, FeatureDependencies.Audience("spolecznosc", p, s));
        p.Set(Feature.CommunityStatistics, AccessMode.Everyone);
        Assert.Equal(CommandAudience.Members, FeatureDependencies.Audience("spolecznosc", p, s));
    }
    [Fact]
    public void IndependentSessionsNeedBothMappingsAndViewerVisibility()
    {
        var p = Off();
        var s = new ServerIntegrations { Club = new(ReadingSessions: true, ReadingChronicle: true) };
        s.Set(IntegrationSlot.ReadingSessionAnnouncements, 10);
        Assert.Equal(CommandAudience.Hidden, FeatureDependencies.Audience("oaza", p, s));
        s.Set(IntegrationSlot.ReadingSessionChat, 11);
        Assert.Equal(CommandAudience.Members, FeatureDependencies.Audience("oaza", p, s));
        Assert.False(FeatureDependencies.Home(p, s, [], false, (_, id) => id == 10));
        Assert.True(FeatureDependencies.Home(p, s, [], false, (_, _) => true));
    }
    [Fact]
    public void AllCurrentSlashBuildersHaveARegistrationPlan()
    {
        var p = new FeaturePolicy();
        var s = new ServerIntegrations();
        foreach (var b in CommunityFeature.Commands().Concat(PanelFeature.Commands()).Concat(CatalogFeature.Commands()).Concat(SocialFeature.Commands()).Append(AccessPanel.Command()).Append(PrivacyFeature.Command()).Append(PrivacyFeature.PanelCommand()))
            Assert.NotEqual(CommandAudience.Hidden, FeatureDependencies.Audience(b.Name, p, s));
    }
    [Fact]
    public void ConfigurationStatusExplainsMissingDependenciesWithoutMutating()
    {
        var p = new FeaturePolicy();
        var s = new ServerIntegrations { Club = new(AutoRefreshCard: true, ReadingSessions: true) };
        Assert.StartsWith("Zablokowane", FeatureDependencies.OptionStatus(p, s, ClubOption.AutoRefreshCard));
        s.Club = s.Club with
        {
            MonthlyCard = true
        };
        Assert.StartsWith("Niekompletne", FeatureDependencies.OptionStatus(p, s, ClubOption.AutoRefreshCard));
        s.Set(IntegrationSlot.ClubCurrentBook, 10);
        Assert.Equal("Skonfigurowane", FeatureDependencies.OptionStatus(p, s, ClubOption.AutoRefreshCard));
        Assert.StartsWith("Niekompletne", FeatureDependencies.OptionStatus(p, s, ClubOption.ReadingSessions));
        p.Set(Feature.BookClub, AccessMode.Disabled);
        Assert.StartsWith("Zablokowane", FeatureDependencies.OptionStatus(p, s, ClubOption.AutoRefreshCard));
        Assert.True(s.Club.AutoRefreshCard);
        Assert.Null(FeatureAccessService.SocialAction(["privacy", "profile", "0"]));
    }
}
