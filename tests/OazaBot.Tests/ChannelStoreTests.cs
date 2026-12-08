using OazaBot.Infrastructure;
using OazaBot.Features.AutoThreads;
using Xunit;
public sealed class ChannelStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Config => Path.Combine(_dir, "channels.json");
    [Fact]
    public async Task PersistsAndDisables()
    {
        var store = new ChannelStore(Config);
        Assert.Empty(store.List());
        Assert.True(await store.SetAsync(123, true));
        Assert.False(await store.SetAsync(123, true));
        Assert.True(new ChannelStore(Config).Contains(123));
        Assert.True(await store.SetAsync(123, false));
        Assert.Empty(new ChannelStore(Config).List());
    }
    [Fact]
    public async Task ConcurrentWritesDoNotLoseChannels()
    {
        var store = new ChannelStore(Config);
        await Task.WhenAll(Enumerable.Range(1, 30).Select(i => store.SetAsync((ulong)i, true)));
        Assert.Equal(30, new ChannelStore(Config).List().Length);
    }
    [Fact]
    public void InvalidJsonFailsClosed()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Config, "invalid");
        Assert.Throws<System.Text.Json.JsonException>(() => new ChannelStore(Config));
    }
    [Fact]
    public void ThreadTitleDoesNotNeedMessageContent() =>
        Assert.Equal("Dyskusja – czytelnik", AutoThreadFeature.ThreadName("czytelnik"));
    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }
}
