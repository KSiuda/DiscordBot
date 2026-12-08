using OazaBot.Infrastructure;

internal sealed class TestErasureLedger
{
    private readonly string _directory;

    public TestErasureLedger(string directory)
    {
        _directory = directory;
        Checkpoint = directory + "-checkpoint.json";
        Id = Guid.NewGuid();
        Directory.CreateDirectory(directory);
        VerifiedErasureLedger.InitializeEmpty(directory, Checkpoint, Id);
    }

    public Guid Id
    {
        get;
    }
    public string Checkpoint
    {
        get;
    }

    public ErasureLedger Open(bool allowNewIntents = true) =>
        new(VerifiedErasureLedger.Open(_directory, Checkpoint, Id), allowNewIntents);
}
