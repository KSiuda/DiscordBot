using OazaBot.Infrastructure;
using Xunit;
public sealed class ErasureLedgerTests
{
    [Fact]
    public async Task LedgerReplaysPendingIntentAndProtectsOlderBackup()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "ledger");
            var fixture = new TestErasureLedger(path);
            var ledger = fixture.Open();
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            await store.ChangeSocialAsync(d => { d.Social.Profiles[1] = new(Bio: "private"); d.Social.Profiles[2] = new(Bio: "other"); return true; });
            var original = store.Read(d => d, includeSocial: true);
            var backup = new CommunityBackup(2, 5, DateTimeOffset.UtcNow, original, [], null);
            var intent = ledger.Record(5, 1, PersonalDataCategories.Profile);
            ledger.Record(6, 2, PersonalDataCategories.All);
            var reopened = fixture.Open();
            var clean = reopened.SanitizeBackup(backup);
            Assert.False(clean.Community.Social.Profiles.ContainsKey(1));
            Assert.True(clean.Community.Social.Profiles.ContainsKey(2));
            Assert.True(original.Social.Profiles.ContainsKey(1));
            Assert.True(reopened.HasPending(5, 1, store));
            var service = new PersonalErasureService(5, store, new(), reopened, _ => { });
            await service.ReplayAsync();
            Assert.Equal(intent.At, store.PersonalCutoff(1));
            Assert.False(service.Pending(1));
            Assert.Equal("other", store.ReadProfile(2).Bio);
            await store.ChangeSocialAsync(d => { d.Social.Profiles[1] = new(Bio: "new"); return true; });
            await service.ReplayAsync();
            Assert.Equal("new", store.ReadProfile(1).Bio);
            var newer = backup with
            {
                Community = store.Read(d => d, includeSocial: true)
            };
            Assert.Equal("new", reopened.SanitizeBackup(newer).Community.Social.Profiles[1].Bio);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [Fact]
    public async Task ProductionRolloutRequiresExplicitVerifiedDirectoryButStillReplaysExistingIntents()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var app = Path.Combine(root, "wwwroot");
            Directory.CreateDirectory(app);
            var privateRoot = Path.Combine(root, "private");
            Directory.CreateDirectory(privateRoot);
            var path = Path.Combine(privateRoot, "erasures");
            var fixture = new TestErasureLedger(path);
            Assert.False(ErasureLedger.FromConfiguration(app, null).Enabled);
            Assert.Throws<InvalidOperationException>(() => ErasureLedger.FromConfiguration(app, null, true));
            Assert.Throws<InvalidOperationException>(() => ErasureLedger.FromConfiguration(app, path));
            var enabled = ErasureLedger.FromConfiguration(app, path, true, fixture.Checkpoint, fixture.Id.ToString());
            Assert.True(enabled.Enabled);
            var intent = enabled.Record(5, 1, PersonalDataCategories.Profile);
            var disabled = ErasureLedger.FromConfiguration(app, path, false, fixture.Checkpoint, fixture.Id.ToString());
            Assert.False(disabled.Enabled);
            Assert.Throws<InvalidOperationException>(() => disabled.Record(5, 2, PersonalDataCategories.All));
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            await store.ChangeSocialAsync(d => { d.Social.Profiles[1] = new(Bio: "private"); return true; });
            var service = new PersonalErasureService(5, store, new(), disabled, _ => { });
            Assert.False(service.Enabled);
            await service.ReplayAsync();
            Assert.Equal(intent.At, store.PersonalCutoff(1));
            Assert.False(service.Pending(1));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [Fact]
    public async Task DisabledLedgerRejectsErasureAndGateRejectsConcurrentWrite()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommunityStore(Path.Combine(root, "state.json"));
            var gate = new PersonalOperationGate();
            var disabled = new PersonalErasureService(5, store, gate, new ErasureLedger(null), _ => { });
            await Assert.ThrowsAsync<ArgumentException>(() => disabled.EraseAsync(1, PersonalDataCategories.All, false));
            var service = new PersonalErasureService(5, store, gate, new TestErasureLedger(Path.Combine(root, "ledger")).Open(), _ => { });
            using (var lease = gate.TryEnter(1))
            {
                await Assert.ThrowsAsync<ArgumentException>(() => service.EraseAsync(1, PersonalDataCategories.All, false));
            }
            await service.EraseAsync(1, PersonalDataCategories.All, false);
            Assert.False(service.Pending(1));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
