using Microsoft.Extensions.Logging.Abstractions;
using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Hosting;
using OazaBot.Infrastructure.Backups;
public sealed class ReliabilityTests
{
    [Fact]
    public async Task StartupRetriesAndCapsDelay()
    {
        int tries = 0;
        var delays = new List<TimeSpan>();
        var result = await StartupRetry.RunAsync<int>(_ => { if (++tries < 4) throw new IOException(); return Task.FromResult(42); }, NullLogger.Instance, "test", CancellationToken.None, (delay, _) => { delays.Add(delay); return Task.CompletedTask; });
        Assert.Equal(42, result);
        Assert.Equal(new[] { 2d, 4d, 8d }, delays.Select(x => x.TotalSeconds));
        Assert.Equal(60, StartupRetry.Delay(100).TotalSeconds);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StartupRetry.RunAsync(_ => Task.FromResult(1), NullLogger.Instance, "test", cts.Token));
    }
    [Fact]
    public void PrivateBackupPathRequiresKnownLayoutOrExplicitPrivatePath()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var app = Path.Combine(root, "wwwroot");
        try
        {
            Directory.CreateDirectory(app);
            Assert.Null(PrivateStoragePaths.BackupDirectory(app, null));
            Directory.CreateDirectory(Path.Combine(root, "private"));
            Assert.Equal(Path.Combine(root, "private", "backups"), PrivateStoragePaths.BackupDirectory(app, null));
            Assert.Null(PrivateStoragePaths.BackupDirectory(app, "off"));
            Assert.Throws<ArgumentException>(() => PrivateStoragePaths.BackupDirectory(app, Path.Combine(app, "public")));
            Assert.Throws<ArgumentException>(() => PrivateStoragePaths.BackupDirectory(app, root));
            Assert.Throws<ArgumentException>(() => PrivateStoragePaths.BackupDirectory(app, "relative"));
        }
        finally { Directory.Delete(root, true); }
    }
    [Fact]
    public void BackupStateRetainsLastSuccessOnFailureAndIsGuildScoped()
    {
        var d = new BackupDiagnostics();
        var now = DateTimeOffset.UtcNow;
        d.Success(1, now, 100);
        d.Failure(1, "IOException");
        d.Attempt(1, now.AddMinutes(1));
        Assert.Equal(now, d.For(1).LastSuccess);
        Assert.Equal("IOException", d.For(1).Error);
        Assert.Null(d.For(2).LastSuccess);
        d.Success(1, now.AddMinutes(2), 200);
        Assert.Null(d.For(1).Error);
        Assert.Equal(200L, d.For(1).Bytes);
    }
}
