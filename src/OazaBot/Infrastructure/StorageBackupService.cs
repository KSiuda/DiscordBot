using System.Text.Json;
namespace OazaBot.Infrastructure;

// Logical export for single-instance deployment. PostgreSQL native backup/PITR is still recommended.
public sealed class StorageBackupService(GuildRuntimeRegistry registry,IConfiguration config,IHostEnvironment environment,ILogger<StorageBackupService> logger):BackgroundService
{
    private sealed record Backup(int Version,ulong GuildId,DateTimeOffset Created,CommunityData Community,ulong[] Channels);
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var configured=config["Storage:BackupPath"];
        if(string.IsNullOrWhiteSpace(configured))return;
        if(!Path.IsPathFullyQualified(configured)){logger.LogError("Storage backup requires an absolute private directory");return;}
        var directory=Path.GetFullPath(configured);
        var relative=Path.GetRelativePath(environment.ContentRootPath,directory);
        if(relative!=".."&&!relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)&&!Path.IsPathRooted(relative)){
            logger.LogError("Storage backup must be outside the deployed application directory");return;
        }
        while(!ct.IsCancellationRequested){
            foreach(var g in registry.All){
            var store=g.Store;var library=g.Library;var channels=g.Channels;var settings=g.Settings;
            try{
                if(!store.Probe())throw new InvalidOperationException("Storage is not healthy.");
                Directory.CreateDirectory(directory);
                var snapshot=store.Read(d=>d);snapshot.Books=await library.AllAsync(ct);
                var backup=new Backup(1,settings.GuildId,DateTimeOffset.UtcNow,snapshot,channels.List());
                var target=Path.Combine(directory,$"oazabot-{settings.GuildId}-{backup.Created:yyyyMMddTHHmmssfffZ}.json");
                var temp=target+".tmp";
                try{
                    var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None,Options=FileOptions.Asynchronous};
                    if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
                    await using(var stream=new FileStream(temp,options)){await JsonSerializer.SerializeAsync(stream,backup,cancellationToken:ct);await stream.FlushAsync(ct);stream.Flush(true);}
                    File.Move(temp,target);
                    foreach(var old in Directory.EnumerateFiles(directory,$"oazabot-{settings.GuildId}-*.json").OrderByDescending(x=>x,StringComparer.Ordinal).Skip(28))File.Delete(old);
                    logger.LogInformation("Logical backup completed");
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
            catch(Exception ex){logger.LogError(ex,"Logical backup failed");}
            }
            await Task.Delay(TimeSpan.FromHours(6),ct);
        }
    }
}
