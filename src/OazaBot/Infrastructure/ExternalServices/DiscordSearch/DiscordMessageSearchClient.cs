using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace OazaBot.Infrastructure.ExternalServices.DiscordSearch;

// Technical adapter only: the caller must authorize the requester, supply a channel allowlist,
// and revalidate each result before rendering. Never return message bodies or global result counts.
internal enum MessageSearchStatus
{
    Success, Indexing, RateLimited, Unavailable
}

internal sealed record MessageSearchHit(ulong Guild, ulong Channel, ulong Message, ulong Author)
{
    public string Url => $"https://discord.com/channels/{Guild}/{Channel}/{Message}";
}

internal sealed record MessageSearchResult(MessageSearchStatus Status, IReadOnlyList<MessageSearchHit> Hits, TimeSpan? RetryAfter = null);

internal sealed class DiscordMessageSearchClient(HttpClient http)
{
    public const int ChannelLimit = 50;
    public const int ResultLimit = 10;
    private const int ResponseLimit = 2 * 1024 * 1024;

    // Not registered at startup. No redirect, retry, body logging or persisted search history.
    public static HttpClient CreateHttpClient() => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = ResponseLimit
    };

    internal static Uri BuildRequest(ulong guild, IEnumerable<ulong> allowedChannels, string query, ulong? author = null)
    {
        query = query.Trim();
        var channels = allowedChannels.Distinct().ToArray();
        if (guild == 0 || channels.Length is < 1 or > ChannelLimit || channels.Any(x => x == 0) ||
            query.Length is < 2 or > 180 || query.Any(char.IsControl) || author == 0)
            throw new ArgumentException("Nieprawidłowe kryteria wyszukiwania.");
        var filter = string.Join("&", channels.Select(x => "channel_id=" + x.ToString(CultureInfo.InvariantCulture)));
        var authorFilter = author is { } id ? "&author_id=" + id.ToString(CultureInfo.InvariantCulture) : "";
        return new Uri($"https://discord.com/api/v10/guilds/{guild}/messages/search?content={Uri.EscapeDataString(query)}&limit={ResultLimit}&include_nsfw=false&sort_by=relevance&author_type=user&{filter}{authorFilter}");
    }

    public async Task<MessageSearchResult> SearchAsync(string botToken, ulong guild, IEnumerable<ulong> allowedChannels,
        string query, ulong? author = null, CancellationToken ct = default)
    {
        var channels = allowedChannels.Distinct().ToArray();
        var uri = BuildRequest(guild, channels, query, author);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bot", botToken);
        request.Headers.UserAgent.ParseAdd("DiscordBot (https://github.com/KSiuda/OazaBot, 1.0)");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.TooManyRequests)
            {
                var delay = response.Headers.RetryAfter?.Delta;
                if (delay is null && response.Headers.RetryAfter?.Date is { } retryAt)
                    delay = retryAt - DateTimeOffset.UtcNow;
                if (delay is null)
                {
                    using var retry = await ReadJsonAsync(response, timeout.Token);
                    if (retry.RootElement.ValueKind == JsonValueKind.Object &&
                        retry.RootElement.TryGetProperty("retry_after", out var seconds) &&
                        seconds.ValueKind == JsonValueKind.Number && seconds.TryGetDouble(out var value) && double.IsFinite(value) && value >= 0)
                        delay = TimeSpan.FromSeconds(Math.Min(value, 86400));
                }
                var wait = delay is { } d && d > TimeSpan.Zero ? d : TimeSpan.FromSeconds(5);
                return new(response.StatusCode == HttpStatusCode.Accepted ? MessageSearchStatus.Indexing : MessageSearchStatus.RateLimited, [], wait);
            }
            if (response.StatusCode != HttpStatusCode.OK)
                return new(MessageSearchStatus.Unavailable, []);
            using var json = await ReadJsonAsync(response, timeout.Token);
            return new(MessageSearchStatus.Success, ParseHits(json.RootElement, guild, channels, author));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(MessageSearchStatus.Unavailable, []);
        }
        catch (HttpRequestException)
        {
            return new(MessageSearchStatus.Unavailable, []);
        }
        catch (JsonException)
        {
            return new(MessageSearchStatus.Unavailable, []);
        }
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length > ResponseLimit)
            throw new JsonException("Discord search response is too large.");
        return JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
    }

    internal static MessageSearchHit[] ParseHits(JsonElement root, ulong guild, IEnumerable<ulong> allowedChannels, ulong? author = null)
    {
        if (guild == 0 || root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
            throw new JsonException("Unexpected Discord search response.");
        var allowed = allowedChannels.ToHashSet();
        var hits = new List<MessageSearchHit>();
        var seen = new HashSet<(ulong Channel, ulong Message)>();
        foreach (var group in messages.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var message in group.EnumerateArray())
            {
                if (message.ValueKind != JsonValueKind.Object ||
                    !Snowflake(message, "channel_id", out var channel) || !allowed.Contains(channel) ||
                    !Snowflake(message, "id", out var id) ||
                    message.TryGetProperty("guild_id", out _) && (!Snowflake(message, "guild_id", out var actualGuild) || actualGuild != guild) ||
                    !message.TryGetProperty("author", out var member) || member.ValueKind != JsonValueKind.Object ||
                    !Snowflake(member, "id", out var owner) || author is { } expected && owner != expected ||
                    member.TryGetProperty("bot", out var bot) && bot.ValueKind == JsonValueKind.True ||
                    message.TryGetProperty("webhook_id", out _) || !seen.Add((channel, id)))
                    continue;
                hits.Add(new(guild, channel, id, owner));
                if (hits.Count == ResultLimit)
                    return hits.ToArray();
            }
        }
        return hits.ToArray();
    }

    private static bool Snowflake(JsonElement item, string property, out ulong value)
    {
        value = 0;
        return item.TryGetProperty(property, out var raw) && raw.ValueKind == JsonValueKind.String &&
            ulong.TryParse(raw.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value != 0;
    }
}
