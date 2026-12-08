using System.Collections.Concurrent;

namespace OazaBot.Infrastructure;

// Independent write-ahead intents survive logical/native database restoration.
public sealed record ErasureIntent(Guid Id, ulong Guild, ulong Owner, PersonalDataCategories Categories, DateTimeOffset At);

public sealed class ErasureLedger
{
    private readonly VerifiedErasureLedger? _verified;
    private readonly ConcurrentDictionary<(ulong Guild, ulong Owner), DateTimeOffset> _latest = new();
    private readonly object _writeGate = new();
    private readonly bool _allowNewIntents;

    public ErasureLedger(VerifiedErasureLedger? verified, bool allowNewIntents = true)
    {
        _verified = verified;
        _allowNewIntents = allowNewIntents;
        if (verified is not null)
        {
            foreach (var intent in verified.ReadIntents())
                Index(intent);
        }
    }

    public bool Enabled => _allowNewIntents && _verified is { IsHealthy: true };

    public static ErasureLedger Initialize(string root, string? directory, string? checkpointPath, string? ledgerId)
    {
        var paths = ResolvePaths(root, directory, checkpointPath, ledgerId);
        return new ErasureLedger(VerifiedErasureLedger.InitializeEmpty(paths.Directory, paths.Checkpoint, paths.Id), false);
    }

    public static ErasureLedger OpenVerified(string root, string? directory, string? checkpointPath, string? ledgerId, bool allowNewIntents = false)
    {
        var paths = ResolvePaths(root, directory, checkpointPath, ledgerId);
        return new ErasureLedger(VerifiedErasureLedger.Open(paths.Directory, paths.Checkpoint, paths.Id), allowNewIntents);
    }

    public static ErasureLedger FromConfiguration(string root, string? configured, bool verified = false, string? checkpointPath = null, string? ledgerId = null)
    {
        if (!verified && configured is null && checkpointPath is null && ledgerId is null)
            return new ErasureLedger(null);

        return OpenVerified(root, configured, checkpointPath, ledgerId, verified);
    }

    private static (string Directory, string Checkpoint, Guid Id) ResolvePaths(string root, string? directory, string? checkpointPath, string? ledgerId)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(checkpointPath) ||
            !Guid.TryParse(ledgerId, out var identity) || identity == Guid.Empty ||
            !Path.IsPathFullyQualified(checkpointPath))
        {
            throw new InvalidOperationException("Set Storage__ErasureLedgerPath, Storage__ErasureCheckpointPath and Storage__ErasureLedgerId explicitly.");
        }

        var ledgerDirectory = PrivateStoragePaths.BackupDirectory(root, directory)
            ?? throw new InvalidOperationException("A private ledger directory is required.");
        var checkpointDirectory = Path.GetDirectoryName(checkpointPath)
            ?? throw new InvalidOperationException("A private checkpoint directory is required.");
        if (PrivateStoragePaths.BackupDirectory(root, checkpointDirectory) is null)
            throw new InvalidOperationException("A private checkpoint directory is required.");

        return (ledgerDirectory, checkpointPath, identity);
    }

    private void Index(ErasureIntent intent) => _latest.AddOrUpdate((intent.Guild, intent.Owner), intent.At, (_, old) => old > intent.At ? old : intent.At);

    public ErasureIntent[] ForGuild(ulong guild)
    {
        var intents = _verified?.ReadIntents() ?? [];
        return intents.Where(x => x.Guild == guild).OrderBy(x => x.At).ThenBy(x => x.Id).ToArray();
    }

    public bool HasPending(ulong guild, ulong owner, CommunityStore store)
    {
        if (_verified is not null && !_verified.IsHealthy)
            return true;
        return _latest.GetValueOrDefault((guild, owner)) > store.PersonalCutoff(owner);
    }

    public ErasureIntent Record(ulong guild, ulong owner, PersonalDataCategories categories, DateTimeOffset after = default)
    {
        PersonalDataRules.Validate(owner, categories);
        if (!Enabled || _verified is null || guild == 0)
            throw new InvalidOperationException("Rejestr usunięć jest niedostępny.");

        lock (_writeGate)
        {
            var now = DateTimeOffset.UtcNow;
            var last = _latest.GetValueOrDefault((guild, owner));
            if (after > last)
                last = after;
            if (now <= last)
                now = last.AddTicks(1);

            var intent = new ErasureIntent(Guid.NewGuid(), guild, owner, categories, now);
            _verified.Append(intent);
            Index(intent);
            return intent;
        }
    }

    public CommunityBackup SanitizeBackup(CommunityBackup backup)
    {
        var data = backup.Community.Snapshot();
        foreach (var intent in ForGuild(backup.GuildId))
        {
            if (data.PersonalDataCutoffs.GetValueOrDefault(intent.Owner) >= intent.At)
                continue;
            PersonalDataRules.Erase(data, intent.Owner, intent.Categories);
            data.PersonalDataCutoffs[intent.Owner] = intent.At;
        }
        return backup with
        {
            Community = data
        };
    }
}

public sealed class PersonalErasureService(ulong guild, CommunityStore store, PersonalOperationGate gate, ErasureLedger ledger, Action<ulong> invalidate)
{
    public bool Enabled => ledger.Enabled;
    public bool Pending(ulong owner) => ledger.HasPending(guild, owner, store);
    public async Task ReplayAsync(CancellationToken ct = default)
    {
        foreach (var intent in ledger.ForGuild(guild))
            if (intent.At > store.PersonalCutoff(intent.Owner))
            {
                await store.ErasePersonalDataAsync(intent.Owner, intent.Categories, ct, intent.At);
                invalidate(intent.Owner);
            }
    }
    public async Task EraseAsync(ulong owner, PersonalDataCategories categories, bool self, CancellationToken ct = default)
    {
        PersonalDataRules.Validate(owner, categories);
        if (!Enabled)
            throw new ArgumentException("Usuwanie danych jest niedostępne. Skontaktuj się z operatorem.");
        using var lease = gate.TryErase(owner, self) ?? throw new ArgumentException("Trwa inna operacja użytkownika. Spróbuj ponownie.");
        foreach (var pending in ledger.ForGuild(guild).Where(x => x.Owner == owner && x.At > store.PersonalCutoff(owner)))
        {
            await store.ErasePersonalDataAsync(owner, pending.Categories, ct, pending.At);
            invalidate(owner);
        }
        var intent = ledger.Record(guild, owner, categories, store.PersonalCutoff(owner));
        await store.ErasePersonalDataAsync(owner, categories, ct, intent.At);
        invalidate(owner);
    }
}
