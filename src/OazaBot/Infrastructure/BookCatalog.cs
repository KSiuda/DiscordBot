using Microsoft.Extensions.Caching.Memory;
using OazaBot.Infrastructure.ExternalServices.Books;

namespace OazaBot.Infrastructure;

public sealed class BookCatalog(IEnumerable<IBookMetadataProvider> providers, ILogger<BookCatalog> logger)
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 200 });
    private readonly SemaphoreSlim _slots = new(4);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<CatalogSearch>>> _inflight = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ProviderHealth> _health = new();
    private sealed class ProviderHealth
    {
        public int Failures; public long RetryAt;
    }
    public async Task<IReadOnlyList<CatalogBook>> EditionsAsync(CatalogBook work, CancellationToken ct = default)
    {
        var provider = providers.OfType<OpenLibraryProvider>().SingleOrDefault();
        if (provider is null)
            return [];
        var key = "editions:" + work.ExternalId;
        if (_cache.TryGetValue<IReadOnlyList<CatalogBook>>(key, out var cached) && cached is not null)
            return cached;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        if (!await _slots.WaitAsync(TimeSpan.FromSeconds(4), deadline.Token))
            throw new ArgumentException("Katalog jest zajęty. Spróbuj ponownie za chwilę.");
        try
        {
            var editions = await InvokeProviderAsync(provider.Name, t => provider.EditionsAsync(work, t), deadline.Token);
            _cache.Set(key, editions, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10) });
            return editions;
        }
        finally { _slots.Release(); }
    }
    public async Task<CatalogSearch> SearchAsync(string query, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length is < 2 or > 180)
            throw new ArgumentException("Wpisz od 2 do 180 znaków.");
        var key = BookIdentity.Normalize(query);
        if (_cache.TryGetValue<CatalogSearch>(key, out var cached) && cached is not null)
            return cached;
        var task = _inflight.GetOrAdd(key, _ => new Lazy<Task<CatalogSearch>>(() => SearchCoreAsync(key, query), LazyThreadSafetyMode.ExecutionAndPublication));
        return await task.Value.WaitAsync(ct);
    }
    private async Task<CatalogSearch> SearchCoreAsync(string key, string query)
    {
        try
        {
            if (!await _slots.WaitAsync(TimeSpan.FromSeconds(4)))
                throw new ArgumentException("Katalog jest zajęty. Spróbuj ponownie za chwilę.");
            try
            {
                if (_cache.TryGetValue<CatalogSearch>(key, out var cached) && cached is not null)
                    return cached;
                var all = await Task.WhenAll(providers.Select(p => SearchProviderAsync(p, query)));
                var result = new CatalogSearch(all.SelectMany(x => x.Books.Take(8)).DistinctBy(x => (x.Source, x.ExternalId)).Take(16).ToArray(), all.Where(x => x.Failed).Select(x => x.Name).ToArray());
                _cache.Set(key, result, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = result.Unavailable.Count == 0 ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(20) });
                return result;
            }
            finally { _slots.Release(); }
        }
        finally { _inflight.TryRemove(key, out _); }
    }
    private async Task<(string Name, IReadOnlyList<CatalogBook> Books, bool Failed)> SearchProviderAsync(IBookMetadataProvider provider, string query)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try
        {
            return (provider.Name, await InvokeProviderAsync(provider.Name, t => provider.SearchAsync(query, t), timeout.Token), false);
        }
        catch (Exception ex) { logger.LogWarning("Catalog provider {Provider} failed: {Type}", provider.Name, ex.GetType().Name); return (provider.Name, [], true); }
    }
    private async Task<T> InvokeProviderAsync<T>(string name, Func<CancellationToken, Task<T>> invoke, CancellationToken ct)
    {
        var health = _health.GetOrAdd(name, _ => new());
        if (Environment.TickCount64 < Interlocked.Read(ref health.RetryAt))
            throw new ArgumentException("Katalog chwilowo niedostępny.");
        try
        {
            T result;
            try
            {
                result = await invoke(ct);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadGateway or System.Net.HttpStatusCode.ServiceUnavailable or System.Net.HttpStatusCode.GatewayTimeout)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 + Random.Shared.Next(250)), ct);
                result = await invoke(ct);
            }
            Interlocked.Exchange(ref health.Failures, 0);
            return result;
        }
        catch (Exception ex)
        {
            var failures = Interlocked.Increment(ref health.Failures);
            var delay = ex is CatalogRateLimitException limited ? limited.Delay : TimeSpan.FromSeconds(60);
            if (failures >= 3 || ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests })
            {
                long until = Environment.TickCount64 + (long)Math.Max(1000, delay.TotalMilliseconds);
                long existing;
                do
                {
                    existing = Interlocked.Read(ref health.RetryAt);
                    if (existing >= until)
                        break;
                } while (Interlocked.CompareExchange(ref health.RetryAt, until, existing) != existing);
            }
            throw;
        }
    }

}
