using OazaBot.Infrastructure;
using Xunit;

public sealed class VerifiedErasureLedgerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly Guid _id = Guid.NewGuid();

    private string LedgerPath => Path.Combine(_root, "ledger");
    private string CheckpointPath => Path.Combine(_root, "witness", "checkpoint.json");
    private string FirstEntry => Path.Combine(LedgerPath, "intent-0000000001.json");

    public VerifiedErasureLedgerTests()
    {
        Directory.CreateDirectory(LedgerPath);
        Directory.CreateDirectory(Path.GetDirectoryName(CheckpointPath)!);
    }

    [Fact]
    public void ExplicitInitializationAndAppendPreserveAllIntents()
    {
        var ledger = Initialize();
        Assert.Equal(_id, ledger.Id);
        Assert.Empty(ledger.ReadIntents());

        var first = Intent(5, 1, 0);
        var second = Intent(6, 1, 0);
        var third = Intent(5, 1, 1);
        ledger.Append(first);
        ledger.Append(second);
        ledger.Append(third);

        Assert.Equal(new[] { first, second, third }, Open().ReadIntents());
        Assert.Throws<InvalidDataException>(() => Initialize());
    }

    [Fact]
    public void MissingDirectoryAndEmptyReplacementFailClosed()
    {
        var ledger = Initialize();
        ledger.Append(Intent(5, 1, 0));
        Directory.Delete(LedgerPath, recursive: true);

        Assert.Throws<InvalidDataException>(() => Open());
        Assert.False(Directory.Exists(LedgerPath));

        Directory.CreateDirectory(LedgerPath);
        Assert.Throws<InvalidDataException>(() => Open());
        Assert.Throws<InvalidDataException>(() => Initialize());
    }

    [Fact]
    public void MissingCheckpointIsNotRecreated()
    {
        Initialize().Append(Intent(5, 1, 0));
        File.Delete(CheckpointPath);

        Assert.Throws<InvalidDataException>(() => Open());
        Assert.False(File.Exists(CheckpointPath));
    }

    [Fact]
    public void WrongIdentityAndNestedCheckpointAreRejected()
    {
        Initialize();
        Assert.Throws<InvalidDataException>(() => VerifiedErasureLedger.Open(LedgerPath, CheckpointPath, Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => VerifiedErasureLedger.Open(LedgerPath, Path.Combine(LedgerPath, "checkpoint.json"), _id));
    }

    [Fact]
    public void MissingRecordIsDetectedEvenWithValidHeader()
    {
        var ledger = Initialize();
        ledger.Append(Intent(5, 1, 0));
        ledger.Append(Intent(5, 1, 1));
        File.Delete(FirstEntry);

        Assert.Throws<InvalidDataException>(() => Open());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    public void CorruptRecordIsRejected(string contents)
    {
        Initialize().Append(Intent(5, 1, 0));
        File.WriteAllText(FirstEntry, contents);

        Assert.Throws<InvalidDataException>(() => Open());
    }

    [Fact]
    public void ValidJsonWithChangedIntentIsRejectedByDigest()
    {
        Initialize().Append(Intent(5, 1, 0));
        var original = File.ReadAllText(FirstEntry);
        var changed = original.Replace("\"Owner\":1", "\"Owner\":2", StringComparison.Ordinal);
        Assert.NotEqual(original, changed);
        File.WriteAllText(FirstEntry, changed);

        Assert.Throws<InvalidDataException>(() => Open());
    }

    [Fact]
    public void OlderConsistentLedgerCannotOverrideNewerIndependentCheckpoint()
    {
        var ledger = Initialize();
        ledger.Append(Intent(5, 1, 0));
        var previousFiles = Directory.GetFiles(LedgerPath).ToDictionary(path => Path.GetFileName(path), File.ReadAllBytes);
        ledger.Append(Intent(5, 1, 1));

        Directory.Delete(LedgerPath, recursive: true);
        Directory.CreateDirectory(LedgerPath);
        foreach (var (name, bytes) in previousFiles)
            File.WriteAllBytes(Path.Combine(LedgerPath, name), bytes);

        Assert.Throws<InvalidDataException>(() => Open());
    }

    [Fact]
    public void UncheckpointedTailRequiresExplicitRecovery()
    {
        var ledger = Initialize();
        var checkpointBeforeAppend = File.ReadAllBytes(CheckpointPath);
        ledger.Append(Intent(5, 1, 0));
        File.WriteAllBytes(CheckpointPath, checkpointBeforeAppend);

        Assert.Throws<InvalidDataException>(() => Open());
        Assert.True(File.Exists(FirstEntry));
    }

    [Fact]
    public void FailedCheckpointValidationFaultsOpenWriter()
    {
        var ledger = Initialize();
        File.Delete(CheckpointPath);

        Assert.Throws<InvalidDataException>(() => ledger.Append(Intent(5, 1, 0)));
        Assert.Throws<InvalidOperationException>(() => ledger.ReadIntents());
        Assert.Throws<InvalidOperationException>(() => ledger.Append(Intent(5, 1, 1)));
        Assert.False(File.Exists(FirstEntry));
    }

    [Fact]
    public void DuplicateIdsAndNonIncreasingOwnerCutoffsAreRejected()
    {
        var ledger = Initialize();
        var first = Intent(5, 1, 1);
        ledger.Append(first);

        Assert.Throws<InvalidDataException>(() => ledger.Append(first));
        Assert.Throws<InvalidDataException>(() => ledger.Append(Intent(5, 1, 0)));
        Assert.Equal(first, Assert.Single(Open().ReadIntents()));
    }

    [Fact]
    public void MissingPreviouslyAnchoredRecordFaultsOpenWriter()
    {
        var ledger = Initialize();
        ledger.Append(Intent(5, 1, 0));
        File.Delete(FirstEntry);

        Assert.Throws<InvalidDataException>(() => ledger.Append(Intent(5, 1, 1)));
        Assert.Throws<InvalidOperationException>(() => ledger.ReadIntents());
        Assert.False(File.Exists(Path.Combine(LedgerPath, "intent-0000000002.json")));
    }

    private VerifiedErasureLedger Initialize() => VerifiedErasureLedger.InitializeEmpty(LedgerPath, CheckpointPath, _id);
    private VerifiedErasureLedger Open() => VerifiedErasureLedger.Open(LedgerPath, CheckpointPath, _id);

    private static ErasureIntent Intent(ulong guild, ulong owner, int seconds) =>
        new(Guid.NewGuid(), guild, owner, PersonalDataCategories.Profile, DateTimeOffset.UnixEpoch.AddSeconds(seconds));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
