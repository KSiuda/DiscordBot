using OazaBot.Web.Documentation;
using Npgsql;
using OazaBot.Infrastructure;
using OazaBot.Features.Library.Interactions;
using Xunit;
using OazaBot.Hosting;
using OazaBot.Infrastructure.Persistence;

[Collection("PostgreSQL schema")]
public sealed class GuildEnrollmentTests
{
    [Fact]
    public void ApprovalRequiresMembershipAndProtectsPrimary()
    {
        GuildEnrollment[] rows = [new(10, true)];
        Assert.Throws<ArgumentException>(() => GuildEnrollmentRules.RequireChange(10, rows, 20, true, false));
        Assert.Throws<ArgumentException>(() => GuildEnrollmentRules.RequireChange(10, rows, 10, false, true));
        Assert.Throws<ArgumentException>(() => GuildEnrollmentRules.RequireChange(10, rows, 20, false, true));
        GuildEnrollmentRules.RequireChange(10, rows, 20, true, true);
        Assert.Throws<InvalidDataException>(() => GuildEnrollmentRules.Validate(10, [new(10, false)]));
    }
    [Fact]
    public void ActiveLimitDoesNotCountPausedScopesAndRetainedLimitIsBounded()
    {
        var rows = Enumerable.Range(1, GuildEnrollmentRules.MaxActive).Select(i => new GuildEnrollment((ulong)i, true)).ToArray();
        Assert.Throws<ArgumentException>(() => GuildEnrollmentRules.RequireChange(1, rows, 20, true, true));
        rows[1] = rows[1] with
        {
            Enabled = false
        };
        GuildEnrollmentRules.RequireChange(1, rows, 20, true, true);
        var retained = Enumerable.Range(1, GuildEnrollmentRules.MaxRetained).Select(i => new GuildEnrollment((ulong)i, i == 1)).ToArray();
        Assert.Throws<ArgumentException>(() => GuildEnrollmentRules.RequireChange(1, retained, 100, true, true));
        GuildEnrollmentRules.RequireChange(1, retained, 2, true, true);
    }
    [Fact]
    public async Task PauseAndRapidResumeDrainBeforeNewGeneration()
    {
        var gate = new GuildExecutionGate(true);
        Assert.True(gate.TryStart());
        Assert.True(gate.Accepting);
        var generation = gate.Generation;
        var lease = gate.TryEnter(generation);
        Assert.NotNull(lease);
        gate.SetDesired(false);
        Assert.False(gate.Accepting);
        Assert.Null(gate.TryEnter());
        gate.SetDesired(true);
        Assert.False(gate.TryStart());
        Assert.False(gate.Accepting);
        var finish = gate.FinishAsync();
        Assert.False(finish.IsCompleted);
        lease!.Dispose();
        lease.Dispose();
        await finish.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(gate.Stopped);
        Assert.True(gate.TryStart());
        Assert.Null(gate.TryEnter(generation));
        using (var current = gate.TryEnter())
            Assert.NotNull(current);
        await gate.FinishAsync();
        Assert.True(gate.Stopped);
    }
    [Fact]
    public async Task DisconnectedRuntimeStopsAdmissionWithoutChangingAuthorization()
    {
        var gate = new GuildExecutionGate();
        Assert.True(gate.TryStart());
        gate.StopAdmission();
        Assert.True(gate.Desired);
        Assert.False(gate.Accepting);
        await gate.FinishAsync();
        Assert.True(gate.TryStart());
        gate.SetDesired(false);
        await gate.FinishAsync();
        Assert.False(gate.TryStart());
    }
    [Fact]
    public void PausedCommandsKeepOnlyPrivacyAndExport()
    {
        var p = new FeaturePolicy();
        var s = new ServerIntegrations();
        foreach (var b in CommunityFeature.Commands().Concat(PanelFeature.Commands()).Concat(CatalogFeature.Commands()).Concat(SocialFeature.Commands()).Append(AccessPanel.Command()))
            Assert.Equal(CommandAudience.Hidden, GuildEnrollmentCommandRules.Audience(false, b.Name, p, s));
        Assert.Equal(CommandAudience.Hidden, GuildEnrollmentCommandRules.Audience(false, "autothread", p, s));
        Assert.Equal(CommandAudience.Hidden, GuildEnrollmentCommandRules.Audience(false, PanelFeature.LinkMessageCommand, p, s));
        Assert.Equal(CommandAudience.Members, GuildEnrollmentCommandRules.Audience(false, "prywatnosc", p, s));
        Assert.Equal(CommandAudience.Members, GuildEnrollmentCommandRules.Audience(false, "moje-dane", p, s));
        Assert.Equal(CommandAudience.Administration, GuildEnrollmentCommandRules.Audience(true, "autothread", p, s));
    }
    [Fact]
    [Trait("Category", "PostgreSQL")]
    public async Task PostgresPersistsApprovalAndDoesNotReseedPausedGuilds()
    {
        var connection = TestEnvironment.RequirePostgres();
        var primary = (ulong)Random.Shared.NextInt64(100, long.MaxValue - 100);
        var a = primary + 1;
        var b = primary + 2;
        var other = primary + 3;
        var store = new GuildEnrollmentStore(connection, primary);
        try
        {
            var initial = await store.InitializeAsync([primary, a]);
            Assert.Equal(new[] { new GuildEnrollment(primary, true), new GuildEnrollment(a, true) }, initial);
            await store.SetAsync(a, false, false);
            await store.SetAsync(b, true, true);
            var reload = new GuildEnrollmentStore(connection, primary);
            var rows = await reload.InitializeAsync(() => throw new InvalidOperationException("seed must not be evaluated"));
            Assert.Contains(new GuildEnrollment(a, false), rows);
            Assert.Contains(new GuildEnrollment(b, true), rows);
            await Assert.ThrowsAsync<ArgumentException>(() => reload.SetAsync(other, true, false));
            await Assert.ThrowsAsync<ArgumentException>(() => reload.SetAsync(primary, false, true));
            var isolated = await new GuildEnrollmentStore(connection, other).InitializeAsync([other]);
            Assert.Equal(new[] { new GuildEnrollment(other, true) }, isolated);
            Assert.DoesNotContain(await reload.InitializeAsync([primary]), x => x.Id == other);
        }
        finally
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var cmd = new NpgsqlCommand("DELETE FROM oazabot_guild_enrollments_v1 WHERE installation=@primary OR installation=@other", db);
            cmd.Parameters.AddWithValue("primary", primary.ToString(System.Globalization.CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("other", other.ToString(System.Globalization.CultureInfo.InvariantCulture));
            await cmd.ExecuteNonQueryAsync();
        }
    }
    [Fact]
    public void InstallationPageIsEmbedded()
    {
        var html = DocumentationSite.Render("installation");
        Assert.NotNull(html);
        Assert.Contains("/admin/servers", html);
        Assert.Contains("AKTYWUJ", html);
    }
}
