using System.Collections.Concurrent;
using System.Text.Json;
namespace OazaBot.Infrastructure;

// Independent write-ahead intents survive logical/native database restoration.
// Single operator process; the private directory must be protected and backed up independently.
public sealed record ErasureIntent(Guid Id, ulong Guild, ulong Owner, PersonalDataCategories Categories, DateTimeOffset At);
public sealed class ErasureLedger
{
    private readonly string? _directory;
    private readonly VerifiedErasureLedger? _verified;
    private readonly ConcurrentDictionary<Guid, ErasureIntent> _intents = new();
    private readonly ConcurrentDictionary<(ulong Guild, ulong Owner), DateTimeOffset> _latest = new();
    private readonly object _writeGate = new();
    private readonly bool _allowNewIntents;
    public bool Enabled => _allowNewIntents && (_verified is not null ? _verified.IsHealthy : _directory is not null);
    public ErasureLedger(string? directory, bool allowNewIntents = true)
    {
        _directory = directory;
        _allowNewIntents = allowNewIntents;
        if (directory is null)
            return;
        if (Directory.Exists(directory) && (File.Exists(Path.Combine(directory, "ledger.json")) ||
            Directory.EnumerateFileSystemEntries(directory, "intent-*.json").Any()))
            throw new InvalidDataException("A versioned ledger requires its independent checkpoint and expected identity.");
        Directory.CreateDirectory(directory);
        foreach (var path in Directory.EnumerateFiles(directory, "erase-*.json"))
        {
            var intent = JsonSerializer.Deserialize<ErasureIntent>(File.ReadAllText(path)) ?? throw new InvalidDataException("Invalid erasure ledger.");
            PersonalDataRules.Validate(intent.Owner, intent.Categories);
            if (intent.Id == Guid.Empty || intent.Guild == 0 || intent.At == default || Path.GetFileName(path) != $"erase-{intent.Id:N}.json" || !_intents.TryAdd(intent.Id, intent))
                throw new InvalidDataException("Invalid erasure ledger record.");
            Index(intent);
        }
    }
    private ErasureLedger(VerifiedErasureLedger verified, bool allowNewIntents)
    {
        _verified = verified;
        _allowNewIntents = allowNewIntents;
        foreach (var intent in verified.ReadIntents())
            Index(intent);
    }

    public static ErasureLedger OpenVerified(string root, string? directory, string? checkpointPath, string? ledgerId, bool allowNewIntents = false)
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

        return new ErasureLedger(VerifiedErasureLedger.Open(ledgerDirectory, checkpointPath, identity), allowNewIntents);
    }

    private void Index(ErasureIntent intent) => _latest.AddOrUpdate((intent.Guild, intent.Owner), intent.At, (_, old) => old > intent.At ? old : intent.At);
    public static ErasureLedger FromConfiguration(string root, string? configured, bool verified = false, string? checkpointPath = null, string? ledgerId = null)
    {
        if (checkpointPath is not null || ledgerId is not null)
            return OpenVerified(root, configured, checkpointPath, ledgerId, verified);

        var privateRoot = PrivateStoragePaths.ExistingPrivateRoot(root);
        var path = string.IsNullOrWhiteSpace(configured) ? privateRoot is null ? null : Path.Combine(privateRoot, "erasures") : configured;
        // Explicit operator attestation and directory are required before accepting new requests.
        // Existing intents are loaded and replayed even with the rollout switch off.
        var directory = path is null ? null : PrivateStoragePaths.BackupDirectory(root, path);
        var allowNewIntents = verified && !string.IsNullOrWhiteSpace(configured);
        if (allowNewIntents && directory is not null && !Directory.Exists(directory))
            throw new InvalidDataException("The configured legacy ledger directory is missing.");
        return new ErasureLedger(directory, allowNewIntents);
    }
    public ErasureIntent[] ForGuild(ulong guild)
    {
        IEnumerable<ErasureIntent> intents = _verified is null ? _intents.Values : _verified.ReadIntents();
        return intents.Where(x => x.Guild == guild).OrderBy(x => x.At).ThenBy(x => x.Id).ToArray();
    }

    public bool HasPending(ulong guild, ulong owner, CommunityStore store)
    {
        // An ambiguous ledger write must not permit personal operations.
        if (_verified is not null && !_verified.IsHealthy)
            return true;
        return _latest.GetValueOrDefault((guild, owner)) > store.PersonalCutoff(owner);
    }
    public ErasureIntent Record(ulong guild, ulong owner, PersonalDataCategories categories, DateTimeOffset after = default)
    {
        PersonalDataRules.Validate(owner, categories);
        if (!Enabled || guild == 0)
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
            if (_verified is not null)
            {
                _verified.Append(intent);
                Index(intent);
                return intent;
            }

            var path = Path.Combine(_directory!, $"erase-{intent.Id:N}.json");
            var temp = path + ".tmp";
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
                if (!OperatingSystem.IsWindows())
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var stream = new FileStream(temp, options))
                {
                    JsonSerializer.Serialize(stream, intent);
                    stream.Flush(true);
                }
                File.Move(temp, path);
                _intents[intent.Id] = intent;
                Index(intent);
                return intent;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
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
