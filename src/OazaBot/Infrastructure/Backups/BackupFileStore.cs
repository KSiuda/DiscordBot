using System.Text.Json;

namespace OazaBot.Infrastructure.Backups;

// A completed backup becomes visible only after the temporary file has been flushed and renamed.
internal static class BackupFileStore
{
    private const int RetainedBackups = 28;

    private static IOrderedEnumerable<string> Files(string directory, ulong guildId) =>
        Directory.EnumerateFiles(directory, $"oazabot-{guildId}-*.json").OrderByDescending(x => x, StringComparer.Ordinal);

    public static string? Latest(string directory, ulong guildId) => Files(directory, guildId).FirstOrDefault();

    public static async Task<long> WriteAsync(string directory, ulong guildId, CommunityBackup backup, CancellationToken ct)
    {
        var target = Path.Combine(directory, $"oazabot-{guildId}-{backup.Created:yyyyMMddTHHmmssfffZ}.json");
        var temp = target + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var stream = new FileStream(temp, options))
            {
                await JsonSerializer.SerializeAsync(stream, backup, cancellationToken: ct);
                await stream.FlushAsync(ct);
                stream.Flush(true);
            }
            File.Move(temp, target);
            return new FileInfo(target).Length;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Prune(string directory, ulong guildId)
    {
        foreach (var old in Files(directory, guildId).Skip(RetainedBackups))
            File.Delete(old);
    }
}
