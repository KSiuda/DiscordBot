using System.Text.Json;
using OazaBot.Hosting;
namespace OazaBot.Infrastructure;

// Logical export for single-instance deployment. PostgreSQL native backup/PITR is still recommended.
public sealed class StorageBackupService(GuildRuntimeRegistry registry, IConfiguration config, IHostEnvironment environment, BackupDiagnostics diagnostics, ILogger<StorageBackupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        string? directory;
        try
        {
            directory = PrivateStoragePaths.BackupDirectory(environment.ContentRootPath, config["Storage:BackupPath"]);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            diagnostics.Configure("invalid");
            logger.LogError("Invalid private backup configuration: {Type}", ex.GetType().Name);
            return;
        }
        diagnostics.Configure(directory is null ? "disabled" : "enabled");
        if (directory is null)
            return;
        while (!registry.Initialized && !ct.IsCancellationRequested)
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        var known = new HashSet<ulong>();
        while (!ct.IsCancellationRequested)
        {
            foreach (var g in registry.All)
            {
                if (known.Contains(g.Settings.GuildId) && diagnostics.For(g.Settings.GuildId).Error is null && diagnostics.For(g.Settings.GuildId).LastSuccess is { } last && DateTimeOffset.UtcNow - last < TimeSpan.FromHours(6))
                    continue;
                known.Add(g.Settings.GuildId);
                var store = g.Store;
                var settings = g.Settings;
                var id = settings.GuildId;
                try
                {
                    Directory.CreateDirectory(directory);
                    // Recover the timestamp of a completed local file after an app restart.
                    var previous = Directory.EnumerateFiles(directory, $"oazabot-{id}-*.json").OrderByDescending(x => x, StringComparer.Ordinal).FirstOrDefault();
                    if (previous is not null)
                        diagnostics.Discovered(id, new DateTimeOffset(File.GetLastWriteTimeUtc(previous)));
                    diagnostics.Attempt(id, DateTimeOffset.UtcNow);
                    if (!await store.ProbeAsync(ct))
                        throw new InvalidOperationException("Storage is not healthy.");
                    var backup = await store.ExportAsync(id, g.Channels, ct);
                    var target = Path.Combine(directory, $"oazabot-{id}-{backup.Created:yyyyMMddTHHmmssfffZ}.json");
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
                        diagnostics.Success(id, DateTimeOffset.UtcNow, new FileInfo(target).Length);
                        foreach (var old in Directory.EnumerateFiles(directory, $"oazabot-{id}-*.json").OrderByDescending(x => x, StringComparer.Ordinal).Skip(28))
                            File.Delete(old);
                        logger.LogInformation("Logical backup completed for guild {GuildId}", id);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) { diagnostics.Failure(id, ex.GetType().Name); logger.LogError(ex, "Logical backup failed for guild {GuildId}", id); }
            }
            // Discover newly approved scopes promptly, retaining the normal six-hour backup cadence.
            await Task.Delay(TimeSpan.FromMinutes(5), ct);
        }
    }
}
