using OazaBot.Infrastructure;

namespace OazaBot.Features.Library;

// Shared per guild runtime by community statistics, group challenges and the chronicle.
// Callers remain responsible for selecting and revalidating eligible owners.
internal sealed class ReadingTotalsCache(LibraryRepository library)
{
    private readonly SemaphoreSlim _aggregateGate = new(1, 1);
    private readonly Dictionary<string, (ReadingTotals Value, DateTimeOffset Until)> _aggregateCache = new();
    private long _aggregateGeneration;
    public void Invalidate() => Interlocked.Increment(ref _aggregateGeneration);
    public async Task<ReadingTotals> GetAsync(HashSet<ulong> owners, DateOnly start, DateOnly end)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join(",", owners.Order()))));
        var key = $"{Volatile.Read(ref _aggregateGeneration)}/{start:yyyy-MM-dd}/{end:yyyy-MM-dd}/{hash}";
        if (!await _aggregateGate.WaitAsync(TimeSpan.FromSeconds(3)))
            throw new ArgumentException("Statystyki są chwilowo zajęte. Spróbuj ponownie.");
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (_aggregateCache.TryGetValue(key, out var hit) && hit.Until > now)
                return hit.Value;
            foreach (var k in _aggregateCache.Where(x => x.Value.Until <= now).Select(x => x.Key).ToArray())
                _aggregateCache.Remove(k);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var totals = await library.TotalsAsync(owners, start, end, timeout.Token);
            if (_aggregateCache.Count >= 64)
                _aggregateCache.Clear();
            _aggregateCache[key] = (totals, DateTimeOffset.UtcNow.AddSeconds(30));
            return totals;
        }
        finally { _aggregateGate.Release(); }
    }
}
