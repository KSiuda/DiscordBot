using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OazaBot.Infrastructure;

public sealed record LegacyLedgerInventory(int Count, string Digest);

// Offline migration only. Stop every writer and compare the inventory against
// trusted backups and database cutoffs before approving the migration.
public static class LegacyErasureLedgerMigration
{
    public static LegacyLedgerInventory Inspect(string sourceDirectory) => Load(sourceDirectory).Inventory;

    public static VerifiedErasureLedger Migrate(
        string sourceDirectory,
        string targetDirectory,
        string checkpointPath,
        Guid ledgerId,
        LegacyLedgerInventory approved)
    {
        RequireSeparatePaths(sourceDirectory, targetDirectory, checkpointPath);
        var snapshot = Load(sourceDirectory);
        if (snapshot.Inventory != approved)
            throw new InvalidDataException("Legacy ledger differs from the approved inventory.");

        var target = VerifiedErasureLedger.InitializeEmpty(targetDirectory, checkpointPath, ledgerId);
        foreach (var intent in snapshot.Intents)
            target.Append(intent);

        // A changed source invalidates the migration. Never automatically switch
        // configuration to the target, even if its own checkpoint is consistent.
        if (Inspect(sourceDirectory) != approved)
            throw new InvalidDataException("Legacy ledger changed during migration. Do not activate the target.");

        return VerifiedErasureLedger.Open(targetDirectory, checkpointPath, ledgerId);
    }

    private static (LegacyLedgerInventory Inventory, ErasureIntent[] Intents) Load(string directory)
    {
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
            throw new InvalidDataException("An existing absolute legacy ledger directory is required.");

        VerifiedErasureLedger.RejectLinkedAncestors(directory);
        var files = Directory.EnumerateFileSystemEntries(directory).OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal).ToArray();
        if (files.Length == 0)
            throw new InvalidDataException("An empty legacy directory cannot establish continuity. Use explicit initialization only for a new installation.");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var intents = new List<ErasureIntent>();
        var ids = new HashSet<Guid>();

        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
                !name.StartsWith("erase-", StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Unexpected legacy ledger entry; inspect it before migration.");
            }

            var bytes = File.ReadAllBytes(path);
            ErasureIntent? intent;
            try
            {
                intent = JsonSerializer.Deserialize<ErasureIntent>(bytes);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("Invalid legacy ledger record.", ex);
            }

            VerifiedErasureLedger.ValidateIntent(intent);
            if (intent is null || name != $"erase-{intent.Id:N}.json" || !ids.Add(intent.Id))
                throw new InvalidDataException("Legacy ledger record identity is invalid.");

            // Canonical filename plus fixed-length digest of the original bytes.
            hash.AppendData(Encoding.UTF8.GetBytes(name + ":" + Convert.ToHexString(SHA256.HashData(bytes)) + "\n"));
            intents.Add(intent);
        }

        var ordered = intents.OrderBy(intent => intent.At).ThenBy(intent => intent.Id).ToArray();
        var latest = new Dictionary<(ulong Guild, ulong Owner), DateTimeOffset>();
        foreach (var intent in ordered)
        {
            var key = (intent.Guild, intent.Owner);
            if (latest.TryGetValue(key, out var previous) && intent.At <= previous)
                throw new InvalidDataException("Legacy owner cutoff sequence is ambiguous.");
            latest[key] = intent.At;
        }

        return (new LegacyLedgerInventory(ordered.Length, Convert.ToHexString(hash.GetHashAndReset())), ordered);
    }

    private static void RequireSeparatePaths(string source, string target, string checkpoint)
    {
        if (!Path.IsPathFullyQualified(source) || !Path.IsPathFullyQualified(target) || !Path.IsPathFullyQualified(checkpoint))
            throw new ArgumentException("Migration requires absolute paths.");

        var sourcePath = Path.GetFullPath(source);
        var targetPath = Path.GetFullPath(target);
        var checkpointPath = Path.GetFullPath(checkpoint);
        if (Contains(sourcePath, targetPath) || Contains(targetPath, sourcePath) || Contains(sourcePath, checkpointPath))
            throw new ArgumentException("Migration must use a separate target directory and checkpoint outside the legacy directory.");
    }

    private static bool Contains(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
