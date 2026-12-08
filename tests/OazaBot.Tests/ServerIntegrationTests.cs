using OazaBot.Infrastructure;
using Xunit;

public sealed class ServerIntegrationTests
{
    [Fact]
    public void SlotsAreTypedAndRejectCrossGuildAndEveryoneTargets()
    {
        Assert.Equal(Enum.GetValues<IntegrationSlot>().Length, ServerIntegrationRules.Definitions.Select(x => x.Slot).Distinct().Count());
        Assert.Equal(IntegrationKind.Text, ServerIntegrationRules.Definition(IntegrationSlot.NextRead).Kind);
        Assert.True(ServerIntegrationRules.TrySlot("ClubMemberRole", out var slot));
        Assert.False(ServerIntegrationRules.TrySlot("999", out _));
        Assert.False(ServerIntegrationRules.TrySlot("0", out _));
        var member = ServerIntegrationRules.Definition(slot);
        Assert.True(ServerIntegrationRules.IsTargetAllowed(member, IntegrationKind.Role, 1, 1, 2));
        Assert.False(ServerIntegrationRules.IsTargetAllowed(member, IntegrationKind.Role, 1, 1, 1));
        Assert.False(ServerIntegrationRules.IsTargetAllowed(member, IntegrationKind.Role, 1, 2, 2));
        Assert.False(ServerIntegrationRules.IsTargetAllowed(member, IntegrationKind.Text, 1, 1, 2));
        var forum = ServerIntegrationRules.Definition(IntegrationSlot.BuddyRead);
        Assert.True(ServerIntegrationRules.IsTargetAllowed(forum, IntegrationKind.Forum, 1, 1, 3));
        Assert.False(ServerIntegrationRules.IsTargetAllowed(forum, IntegrationKind.Text, 1, 1, 3));
    }

    [Fact]
    public async Task SettingsPersistAndSnapshotsAreDetachedWithoutChangingLegacyState()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "community.json");
            var store = new CommunityStore(path);
            Assert.Empty(store.ReadIntegrations().Targets);
            await store.ChangeAsync(d =>
            {
                d.ClubDiscussionChannel = 123;
                d.EnabledChannels.Add(321);
                d.Integrations.Set(IntegrationSlot.ClubDiscussion, 456);
                d.Integrations.Set(IntegrationSlot.BuddyRead, 789);
                return true;
            });
            var snapshot = store.ReadIntegrations();
            snapshot.Set(IntegrationSlot.BuddyRead, 0);
            Assert.Equal(789UL, store.ReadIntegrations().Get(IntegrationSlot.BuddyRead));
            var reopened = new CommunityStore(path);
            Assert.Equal(456UL, reopened.ReadIntegrations().Get(IntegrationSlot.ClubDiscussion));
            Assert.Equal(123UL, reopened.Read(d => d.ClubDiscussionChannel));
            Assert.True(reopened.ChannelEnabled(321));
            await reopened.ChangeAsync(d => { d.Integrations.Set(IntegrationSlot.BuddyRead, 0); return true; });
            var after = new CommunityStore(path);
            Assert.Equal(0UL, after.ReadIntegrations().Get(IntegrationSlot.BuddyRead));
            Assert.Equal(456UL, after.ReadIntegrations().Get(IntegrationSlot.ClubDiscussion));
            Assert.Empty(new CommunityStore(Path.Combine(root, "other-guild.json")).ReadIntegrations().Targets);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("panel:123:nav:integrations")]
    [InlineData("panel:123:action:integrations")]
    [InlineData("panel:123:modal:integrations.ClubMemberRole")]
    public void AllIntegrationRoutesRequireAdmin(string id)
    {
        var operation = FeatureAccessService.PanelAccess(id);
        Assert.True(operation.Known);
        Assert.True(operation.AdminOnly);
        Assert.False(FeatureAccessService.Authorize(new FeaturePolicy(), operation, Array.Empty<ulong>(), false).Allowed);
        Assert.True(FeatureAccessService.Authorize(new FeaturePolicy(), operation, Array.Empty<ulong>(), true).Allowed);
    }
}
