using System.Text.Json;
using OazaBot.Infrastructure;
using OazaBot.Infrastructure.Backups;
using Xunit;

public sealed class BackupFileStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static CommunityBackup Backup(ulong guild, DateTimeOffset time) =>
        new(2, guild, time, new CommunityData { Questions = ["Question"] }, [42UL], new Dictionary<ulong, int> { [7] = 3 });

    [Fact]
    public async Task CompletedBackupRetainsExistingFileNameAndPayload()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var backup = Backup(7, Now);
            var bytes = await BackupFileStore.WriteAsync(root, 7, backup, CancellationToken.None);
            var file = Assert.Single(Directory.GetFiles(root));
            Assert.Equal("oazabot-7-20261208T120000000Z.json", Path.GetFileName(file));
            Assert.Equal(file, BackupFileStore.Latest(root, 7));
            Assert.Equal(new FileInfo(file).Length, bytes);
            Assert.Null(BackupFileStore.Latest(root, 8));
            var restored = JsonSerializer.Deserialize<CommunityBackup>(await File.ReadAllTextAsync(file));
            Assert.NotNull(restored);
            Assert.Equal(7UL, restored.GuildId);
            Assert.Equal(2, restored.Version);
            Assert.Equal(Now, restored.Created);
            Assert.Equal("Question", Assert.Single(restored.Community.Questions));
            Assert.Equal(42UL, Assert.Single(restored.Channels));
            Assert.Equal(3, restored.LibraryNextIds![7]);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void RetentionKeepsNewest28FilesForOnlyRequestedGuild()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string Name(ulong guild, int number) => Path.Combine(root, $"oazabot-{guild}-{Now.AddMinutes(number):yyyyMMddTHHmmssfffZ}.json");
            for (var i = 0; i < 31; i++)
            {
                File.WriteAllText(Name(7, i), "{}");
                File.WriteAllText(Name(8, i), "{}");
            }
            var unrelated = Path.Combine(root, "unrelated.json");
            var temp = Name(7, 31) + ".tmp";
            File.WriteAllText(unrelated, "{}");
            File.WriteAllText(temp, "{}");

            BackupFileStore.Prune(root, 7);

            Assert.Equal(28, Directory.GetFiles(root, "oazabot-7-*.json").Length);
            Assert.Equal(31, Directory.GetFiles(root, "oazabot-8-*.json").Length);
            Assert.False(File.Exists(Name(7, 2)));
            Assert.True(File.Exists(Name(7, 3)));
            Assert.Equal(Name(7, 30), BackupFileStore.Latest(root, 7));
            Assert.True(File.Exists(temp));
            Assert.True(File.Exists(unrelated));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task CancelledWriteDoesNotPublishIncompleteBackup()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BackupFileStore.WriteAsync(root, 7, Backup(7, Now), new CancellationToken(true)));
            Assert.Empty(Directory.GetFiles(root));
            Assert.Null(BackupFileStore.Latest(root, 7));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
