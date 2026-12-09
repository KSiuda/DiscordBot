using System.Net;
using System.Text.Json;
using OazaBot.Infrastructure.ExternalServices.DiscordSearch;
using Xunit;

public sealed class DiscordMessageSearchClientTests
{
    [Fact]
    public void QueryUsesOnlyExplicitChannelsAndEscapesUserInput()
    {
        var uri = DiscordMessageSearchClient.BuildRequest(1, [10, 11, 10], "tytuł&channel_id=99", 42);
        Assert.Equal("discord.com", uri.Host);
        Assert.Equal("/api/v10/guilds/1/messages/search", uri.AbsolutePath);
        Assert.Contains("channel_id=10&channel_id=11", uri.Query);
        Assert.Contains("content=tytu%C5%82%26channel_id%3D99", uri.Query);
        Assert.DoesNotContain("&channel_id=99", uri.Query);
        Assert.Contains("include_nsfw=false", uri.Query);
        Assert.Contains("author_id=42", uri.Query);
        Assert.Throws<ArgumentException>(() => DiscordMessageSearchClient.BuildRequest(1, [], "title"));
        Assert.Throws<ArgumentException>(() => DiscordMessageSearchClient.BuildRequest(1, [10], " "));
    }

    [Fact]
    public void NestedResultsExcludeOtherChannelsGuildsBotsAndDuplicateMessages()
    {
        using var json = JsonDocument.Parse("""
            {"total_results":9999,"messages":[
              [{"guild_id":"1","channel_id":"10","id":"100","author":{"id":"42"},"content":"private text"}],
              [{"channel_id":"10","id":"100","author":{"id":"42"}}],
              [{"guild_id":"2","channel_id":"10","id":"101","author":{"id":"42"}}],
              [{"channel_id":"11","id":"102","author":{"id":"42"}}],
              [{"channel_id":"10","id":"103","author":{"id":"43","bot":true}}],
              [{"channel_id":"10","id":"104","author":{"id":"43"}}]
            ]}
            """);
        var hit = Assert.Single(DiscordMessageSearchClient.ParseHits(json.RootElement, 1, [10], 42));
        Assert.Equal(new MessageSearchHit(1, 10, 100, 42), hit);
        Assert.Equal("https://discord.com/channels/1/10/100", hit.Url);
        Assert.DoesNotContain("private text", JsonSerializer.Serialize(hit));
        Assert.Equal(new ulong[] { 100, 104 }, DiscordMessageSearchClient.ParseHits(json.RootElement, 1, [10]).Select(x => x.Message));
    }

    [Theory]
    [InlineData(202, (int)MessageSearchStatus.Indexing)]
    [InlineData(429, (int)MessageSearchStatus.RateLimited)]
    [InlineData(403, (int)MessageSearchStatus.Unavailable)]
    public async Task ExpectedApiFailuresAreNotRetriedOrExposed(int code, int expected)
    {
        using var handler = new FakeHandler((HttpStatusCode)code);
        using var http = new HttpClient(handler);
        var client = new DiscordMessageSearchClient(http);
        var result = await client.SearchAsync("synthetic-token", 1, [10], "Cienioryt");
        Assert.Equal((MessageSearchStatus)expected, result.Status);
        Assert.Empty(result.Hits);
        Assert.Equal(1, handler.Calls);
        if (code is 202 or 429)
            Assert.Equal(TimeSpan.FromSeconds(7), result.RetryAfter);
    }

    private sealed class FakeHandler(HttpStatusCode code) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal("Bot", request.Headers.Authorization?.Scheme);
            return Task.FromResult(new HttpResponseMessage(code)
            {
                Content = new StringContent("{\"retry_after\":7}")
            });
        }
    }
}
