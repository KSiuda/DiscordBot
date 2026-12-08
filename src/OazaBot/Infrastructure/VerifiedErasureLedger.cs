using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace OazaBot.Infrastructure;

// Single-writer storage primitive. The checkpoint must be protected independently
// from the ledger and database restore set. Opening never creates missing state.
public sealed class VerifiedErasureLedger
{
    private const int FormatVersion = 1;
    private const string HeaderName = "ledger.json";
    private readonly string _directory;
    private readonly string _checkpointPath;
    private readonly List<ErasureIntent> _intents;
    private readonly object _gate = new();
    private Checkpoint _checkpoint;
    private bool _faulted;

    private sealed record Header(int Version, Guid LedgerId);
    private sealed record Checkpoint(int Version, Guid LedgerId, int Count, string Head);
    private sealed record Entry(int Version, Guid LedgerId, int Sequence, string Previous, ErasureIntent Intent);

    private VerifiedErasureLedger(string directory, string checkpointPath, Checkpoint checkpoint, List<ErasureIntent> intents)
    {
        _directory = directory;
        _checkpointPath = checkpointPath;
        _checkpoint = checkpoint;
        _intents = intents;
    }

    public Guid Id => _checkpoint.LedgerId;

    public bool IsHealthy
    {
        get
        {
            lock (_gate)
                return !_faulted;
        }
    }

    public static VerifiedErasureLedger InitializeEmpty(string directory, string checkpointPath, Guid ledgerId)
    {
        var paths = ValidatePaths(directory, checkpointPath, ledgerId);
        if (!Directory.Exists(paths.Directory) || Directory.EnumerateFileSystemEntries(paths.Directory).Any())
            throw new InvalidDataException("Initialization requires an existing empty ledger directory.");
        if (File.Exists(paths.Checkpoint) || Directory.Exists(paths.Checkpoint))
            throw new InvalidDataException("Initialization must not replace a checkpoint.");

        var header = JsonSerializer.SerializeToUtf8Bytes(new Header(FormatVersion, ledgerId));
        var checkpoint = new Checkpoint(FormatVersion, ledgerId, 0, Digest(header));

        // A crash between these writes leaves a detectable incomplete initialization.
        WriteDurable(Path.Combine(paths.Directory, HeaderName), header, replace: false);
        WriteDurable(paths.Checkpoint, JsonSerializer.SerializeToUtf8Bytes(checkpoint), replace: false);
        return Open(paths.Directory, paths.Checkpoint, ledgerId);
    }

    public static VerifiedErasureLedger Open(string directory, string checkpointPath, Guid expectedLedgerId)
    {
        var paths = ValidatePaths(directory, checkpointPath, expectedLedgerId);
        if (!Directory.Exists(paths.Directory) || !File.Exists(paths.Checkpoint))
            throw new InvalidDataException("Ledger directory or independent checkpoint is missing.");

        var headerBytes = ReadRegularFile(Path.Combine(paths.Directory, HeaderName));
        var header = Decode<Header>(headerBytes);
        var checkpoint = Decode<Checkpoint>(ReadRegularFile(paths.Checkpoint));
        if (header.Version != FormatVersion || checkpoint.Version != FormatVersion ||
            header.LedgerId != expectedLedgerId || checkpoint.LedgerId != expectedLedgerId ||
            checkpoint.Count < 0 || !IsDigest(checkpoint.Head))
        {
            throw new InvalidDataException("Ledger identity, version or checkpoint is invalid.");
        }

        // Validate the inventory before using the count from the checkpoint.
        var names = Directory.EnumerateFileSystemEntries(paths.Directory)
            .Select(path => Path.GetFileName(path))
            .ToHashSet(StringComparer.Ordinal);
        if (!names.Remove(HeaderName) || names.Count != checkpoint.Count)
            throw new InvalidDataException("Ledger inventory does not match the independent checkpoint.");

        var intents = new List<ErasureIntent>();
        var ids = new HashSet<Guid>();
        var latest = new Dictionary<(ulong Guild, ulong Owner), DateTimeOffset>();
        var head = Digest(headerBytes);
        for (var index = 0; index < checkpoint.Count; index++)
        {
            var sequence = index + 1;
            var name = EntryName(sequence);
            if (!names.Remove(name))
                throw new InvalidDataException("Ledger sequence is incomplete.");

            var bytes = ReadRegularFile(Path.Combine(paths.Directory, name));
            var entry = Decode<Entry>(bytes);
            if (entry.Version != FormatVersion || entry.LedgerId != expectedLedgerId ||
                entry.Sequence != sequence || entry.Previous != head)
            {
                throw new InvalidDataException("Ledger record chain is invalid.");
            }

            ValidateIntent(entry.Intent);
            var key = (entry.Intent.Guild, entry.Intent.Owner);
            if (!ids.Add(entry.Intent.Id) || latest.TryGetValue(key, out var previous) && entry.Intent.At <= previous)
                throw new InvalidDataException("Ledger intent identity or owner cutoff is invalid.");

            intents.Add(entry.Intent);
            latest[key] = entry.Intent.At;
            head = Digest(bytes);
        }

        if (names.Count != 0 || head != checkpoint.Head)
            throw new InvalidDataException("Ledger head does not match the independent checkpoint.");

        return new VerifiedErasureLedger(paths.Directory, paths.Checkpoint, checkpoint, intents);
    }

    public ErasureIntent[] ReadIntents()
    {
        lock (_gate)
        {
            ThrowIfFaulted();
            return _intents.ToArray();
        }
    }

    // Only return after both the intent and checkpoint are durable. The caller
    // must not apply the deletion to the database before this method returns.
    public void Append(ErasureIntent intent)
    {
        ValidateIntent(intent);
        lock (_gate)
        {
            ThrowIfFaulted();
            if (_intents.Any(existing => existing.Id == intent.Id ||
                existing.Guild == intent.Guild && existing.Owner == intent.Owner && existing.At >= intent.At))
            {
                throw new InvalidDataException("Duplicate intent or non-increasing owner cutoff.");
            }

            try
            {
                // Erasure writes are infrequent. Revalidate the durable inventory
                // before accepting another intent, including records already read.
                var persisted = Open(_directory, _checkpointPath, Id);
                if (persisted._checkpoint != _checkpoint)
                    throw new InvalidDataException("Independent checkpoint changed while the ledger was open.");

                var sequence = checked(_checkpoint.Count + 1);
                var entry = new Entry(FormatVersion, Id, sequence, _checkpoint.Head, intent);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(entry);
                var next = _checkpoint with
                {
                    Count = sequence,
                    Head = Digest(bytes)
                };

                WriteDurable(Path.Combine(_directory, EntryName(sequence)), bytes, replace: false);
                WriteDurable(_checkpointPath, JsonSerializer.SerializeToUtf8Bytes(next), replace: true);
                _checkpoint = next;
                _intents.Add(intent);
            }
            catch
            {
                // No subsequent writes or reads may proceed from an ambiguous
                // in-memory state. Reopening validates the durable inventory.
                _faulted = true;
                throw;
            }
        }
    }

    private void ThrowIfFaulted()
    {
        if (_faulted)
            throw new InvalidOperationException("Ledger write failed; verify durable state before reopening.");
    }

    internal static void ValidateIntent(ErasureIntent? intent)
    {
        if (intent is null || intent.Id == Guid.Empty || intent.Guild == 0 || intent.At == default)
            throw new InvalidDataException("Invalid erasure intent.");
        try
        {
            PersonalDataRules.Validate(intent.Owner, intent.Categories);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("Invalid erasure intent categories or owner.", ex);
        }
    }

    private static (string Directory, string Checkpoint) ValidatePaths(string directory, string checkpointPath, Guid ledgerId)
    {
        if (ledgerId == Guid.Empty || !Path.IsPathFullyQualified(directory) || !Path.IsPathFullyQualified(checkpointPath))
            throw new ArgumentException("Explicit ledger identity and absolute storage paths are required.");

        var ledger = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var checkpoint = Path.GetFullPath(checkpointPath);
        var parent = Path.GetDirectoryName(checkpoint) ?? throw new ArgumentException("Checkpoint directory is required.");
        var relative = Path.GetRelativePath(ledger, checkpoint);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Checkpoint must be outside the ledger directory.");
        if (!Directory.Exists(parent))
            throw new DirectoryNotFoundException("Independent checkpoint directory is missing.");

        RejectLinkedAncestors(ledger);
        RejectLinkedAncestors(checkpoint);
        return (ledger, checkpoint);
    }

    internal static void RejectLinkedAncestors(string path)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) &&
                File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException("Ledger paths must not traverse symbolic links or reparse points.");
            }
        }
    }

    private static byte[] ReadRegularFile(string path)
    {
        if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("A required ledger file is missing or is a link.");
        return File.ReadAllBytes(path);
    }

    private static T Decode<T>(byte[] bytes) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(bytes) ?? throw new InvalidDataException("Invalid ledger JSON.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid ledger JSON.", ex);
        }
    }

    private static string EntryName(int sequence) => "intent-" + sequence.ToString("D10", CultureInfo.InvariantCulture) + ".json";
    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static bool IsDigest(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static void WriteDurable(string path, byte[] bytes, bool replace)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: replace);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}
