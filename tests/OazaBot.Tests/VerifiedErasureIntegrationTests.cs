using OazaBot.Infrastructure;
using Xunit;

public sealed class VerifiedErasureIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly Guid _id = Guid.NewGuid();

    private string App => Path.Combine(_root, "wwwroot");
    private string Ledger => Path.Combine(_root, "ledger");
    private string Checkpoint => Path.Combine(_root, "witness", "checkpoint.json");

    public VerifiedErasureIntegrationTests()
    {
        Directory.CreateDirectory(App);
        Directory.CreateDirectory(Ledger);
        Directory.CreateDirectory(Path.GetDirectoryName(Checkpoint)!);
    }

    [Fact]
    public async Task VerifiedModeReplaysAndSanitizesOlderBackupEvenWithWritesDisabled()
    {
        VerifiedErasureLedger.InitializeEmpty(Ledger, Checkpoint, _id);
        var ledger = ErasureLedger.FromConfiguration(App, Ledger, true, Checkpoint, _id.ToString());
        var store = new CommunityStore(Path.Combine(_root, "state.json"));
        await store.ChangeSocialAsync(data =>
        {
            data.Social.Profiles[1] = new(Bio: "private");
            data.Social.Profiles[2] = new(Bio: "other");
            return true;
        });
        var backup = new CommunityBackup(2, 5, DateTimeOffset.UtcNow, store.Read(data => data, includeSocial: true), [], null);
        var intent = ledger.Record(5, 1, PersonalDataCategories.Profile);

        var reopened = ErasureLedger.OpenVerified(App, Ledger, Checkpoint, _id.ToString());
        Assert.False(reopened.Enabled);
        Assert.True(reopened.HasPending(5, 1, store));
        var sanitized = reopened.SanitizeBackup(backup);
        Assert.False(sanitized.Community.Social.Profiles.ContainsKey(1));
        Assert.True(sanitized.Community.Social.Profiles.ContainsKey(2));

        var service = new PersonalErasureService(5, store, new(), reopened, _ => { });
        await service.ReplayAsync();
        Assert.Equal(intent.At, store.PersonalCutoff(1));
        Assert.False(service.Pending(1));
    }

    [Fact]
    public void RestoreAndRuntimeRejectMissingCheckpointAndPartialConfiguration()
    {
        VerifiedErasureLedger.InitializeEmpty(Ledger, Checkpoint, _id);
        Assert.Throws<InvalidOperationException>(() => ErasureLedger.FromConfiguration(App, Ledger, true, ledgerId: _id.ToString()));
        Assert.Throws<InvalidOperationException>(() => ErasureLedger.OpenVerified(App, Ledger, null, null));
        Assert.Throws<InvalidOperationException>(() => ErasureLedger.FromConfiguration(App, Ledger, true));
        File.Delete(Checkpoint);

        Assert.Throws<InvalidDataException>(() => ErasureLedger.OpenVerified(App, Ledger, Checkpoint, _id.ToString()));
        Assert.False(File.Exists(Checkpoint));
    }

    [Fact]
    public void VersionedRecordsWithoutHeaderCannotBeOpened()
    {
        var ledger = VerifiedErasureLedger.InitializeEmpty(Ledger, Checkpoint, _id);
        ledger.Append(new ErasureIntent(Guid.NewGuid(), 5, 1, PersonalDataCategories.Profile, DateTimeOffset.UtcNow));
        File.Delete(Path.Combine(Ledger, "ledger.json"));

        Assert.Throws<InvalidDataException>(() => ErasureLedger.FromConfiguration(App, Ledger, true, Checkpoint, _id.ToString()));
    }

    [Fact]
    public void MissingVerifiedDirectoryIsNotRecreated()
    {
        Directory.Delete(Ledger);
        Assert.Throws<InvalidDataException>(() => ErasureLedger.FromConfiguration(App, Ledger, true, Checkpoint, _id.ToString()));
        Assert.False(Directory.Exists(Ledger));
    }

    [Fact]
    public void ExplicitInitializationCreatesEmptyLedgerAndNeverOverwritesExistingState()
    {
        var initialized = ErasureLedger.Initialize(App, Ledger, Checkpoint, _id.ToString());
        Assert.False(initialized.Enabled);
        Assert.True(ErasureLedger.FromConfiguration(App, Ledger, true, Checkpoint, _id.ToString()).Enabled);
        Assert.Throws<InvalidDataException>(() => ErasureLedger.Initialize(App, Ledger, Checkpoint, _id.ToString()));
    }

    [Fact]
    public void FailedAppendBlocksFurtherPersonalOperations()
    {
        VerifiedErasureLedger.InitializeEmpty(Ledger, Checkpoint, _id);
        var ledger = ErasureLedger.FromConfiguration(App, Ledger, true, Checkpoint, _id.ToString());
        var store = new CommunityStore(Path.Combine(_root, "state.json"));
        File.Delete(Checkpoint);

        Assert.Throws<InvalidDataException>(() => ledger.Record(5, 1, PersonalDataCategories.Profile));
        Assert.False(ledger.Enabled);
        Assert.True(ledger.HasPending(5, 2, store));
        Assert.Throws<InvalidOperationException>(() => ledger.ForGuild(5));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
