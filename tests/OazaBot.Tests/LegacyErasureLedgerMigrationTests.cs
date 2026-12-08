using OazaBot.Infrastructure;
using Xunit;

public sealed class LegacyErasureLedgerMigrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly Guid _id = Guid.NewGuid();

    private string Source => Path.Combine(_root, "legacy");
    private string Target => Path.Combine(_root, "verified");
    private string Checkpoint => Path.Combine(_root, "witness", "checkpoint.json");

    public LegacyErasureLedgerMigrationTests()
    {
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Target);
        Directory.CreateDirectory(Path.GetDirectoryName(Checkpoint)!);
    }

    [Fact]
    public void MigrationPreservesIntentsAndDoesNotModifySource()
    {
        var legacy = new ErasureLedger(Source);
        var first = legacy.Record(5, 1, PersonalDataCategories.Library);
        var second = legacy.Record(6, 2, PersonalDataCategories.All);
        var third = legacy.Record(5, 1, PersonalDataCategories.Profile, first.At);
        var approved = LegacyErasureLedgerMigration.Inspect(Source);

        var migrated = Migrate(approved);

        Assert.Equal(3, approved.Count);
        Assert.Equal(new[] { first, second, third }.OrderBy(intent => intent.At).ThenBy(intent => intent.Id), migrated.ReadIntents());
        Assert.Equal(approved, LegacyErasureLedgerMigration.Inspect(Source));
        Assert.Equal(migrated.ReadIntents(), VerifiedErasureLedger.Open(Target, Checkpoint, _id).ReadIntents());
        Assert.Throws<InvalidDataException>(() => Migrate(approved));
    }

    [Fact]
    public void ChangedSourceAfterApprovalDoesNotInitializeTarget()
    {
        var legacy = new ErasureLedger(Source);
        legacy.Record(5, 1, PersonalDataCategories.Profile);
        var approved = LegacyErasureLedgerMigration.Inspect(Source);
        legacy.Record(5, 2, PersonalDataCategories.Profile);

        Assert.Throws<InvalidDataException>(() => Migrate(approved));
        Assert.Empty(Directory.GetFileSystemEntries(Target));
        Assert.False(File.Exists(Checkpoint));
    }

    [Fact]
    public void EmptyAndMissingSourcesAreRejected()
    {
        Assert.Throws<InvalidDataException>(() => LegacyErasureLedgerMigration.Inspect(Source));
        Directory.Delete(Source);
        Assert.Throws<InvalidDataException>(() => LegacyErasureLedgerMigration.Inspect(Source));
        Assert.False(Directory.Exists(Source));
    }

    [Fact]
    public void UnknownOrInterruptedFileCannotBeSilentlyIgnored()
    {
        var legacy = new ErasureLedger(Source);
        legacy.Record(5, 1, PersonalDataCategories.Profile);
        File.WriteAllText(Path.Combine(Source, "erase-interrupted.json.tmp"), "{}");

        Assert.Throws<InvalidDataException>(() => LegacyErasureLedgerMigration.Inspect(Source));
    }

    [Fact]
    public void IncorrectRecordNameIsRejected()
    {
        var legacy = new ErasureLedger(Source);
        var intent = legacy.Record(5, 1, PersonalDataCategories.Profile);
        File.Move(Path.Combine(Source, $"erase-{intent.Id:N}.json"), Path.Combine(Source, $"erase-{Guid.NewGuid():N}.json"));

        Assert.Throws<InvalidDataException>(() => LegacyErasureLedgerMigration.Inspect(Source));
    }

    [Fact]
    public void MigrationCannotWriteIntoSource()
    {
        new ErasureLedger(Source).Record(5, 1, PersonalDataCategories.Profile);
        var approved = LegacyErasureLedgerMigration.Inspect(Source);

        Assert.Throws<ArgumentException>(() => LegacyErasureLedgerMigration.Migrate(Source, Source, Checkpoint, _id, approved));
        Assert.Throws<ArgumentException>(() => LegacyErasureLedgerMigration.Migrate(Source, Target, Path.Combine(Source, "checkpoint.json"), _id, approved));
        Assert.Equal(approved, LegacyErasureLedgerMigration.Inspect(Source));
    }

    private VerifiedErasureLedger Migrate(LegacyLedgerInventory approved) =>
        LegacyErasureLedgerMigration.Migrate(Source, Target, Checkpoint, _id, approved);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
