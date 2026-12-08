using OazaBot.Infrastructure.Persistence;
using OazaBot.Features.CommonReadings;
using OazaBot.Features.ReadingTrends;

namespace OazaBot.Infrastructure;

// A library transaction owns one reader's collection; callers cannot mutate another owner.
// In PostgreSQL mode different readers no longer contend on the community state revision.
public sealed class LibraryRepository(CommunityStore store, PostgresLibraryRepository? postgres = null)
{
    public Task<T> ReadAsync<T>(ulong owner, Func<CommunityData, T> read, CancellationToken ct = default)
        => postgres is null ? Task.FromResult(store.Read(d => read(new CommunityData { Books = d.Books.Where(b => b.Owner == owner).ToList(), NextId = d.NextId }))) : postgres.ReadAsync(owner, read, ct);
    public Task<T> ChangeAsync<T>(ulong owner, Func<CommunityData, T> change, CancellationToken ct = default)
    {
        if (postgres is not null)
            return postgres.ChangeAsync(owner, change, ct);
        return store.ChangeAsync(d =>
        {
            var local = new CommunityData { Books = d.Books.Where(b => b.Owner == owner).ToList(), NextId = d.NextId };
            var result = change(local);
            PostgresLibraryRepository.Validate(owner, local);
            d.Books.RemoveAll(b => b.Owner == owner);
            d.Books.AddRange(local.Books);
            d.NextId = local.NextId;
            return result;
        }, ct);
    }
    public Task<Book?> GetAsync(ulong owner, int id, CancellationToken ct = default) => postgres is null ? Task.FromResult(store.Read(d => d.Books.FirstOrDefault(b => b.Owner == owner && b.Id == id))) : postgres.GetAsync(owner, id, ct);
    public Task<ReadingTotals> TotalsAsync(HashSet<ulong> owners, DateOnly start, DateOnly end, CancellationToken ct = default) => owners.Count == 0 ? Task.FromResult(new ReadingTotals(0, 0, 0)) : postgres is null ? Task.FromResult(store.Read(d => SocialRules.Totals(d.Books, owners, start, end))) : postgres.TotalsAsync(owners, start, end, ct);
    public Task<ReadingTrendBucket[]> TrendsAsync(HashSet<ulong> owners, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        ReadingTrendRules.ValidatePeriod(start, end);
        if (owners.Count < ReadingTrendRules.MinimumReaders)
            return Task.FromResult(Array.Empty<ReadingTrendBucket>());
        return postgres is null ? Task.FromResult(store.Read(d => ReadingTrendRules.Build(d.Books, owners, start, end))) : postgres.TrendsAsync(owners, start, end, ct);
    }
    public Task<SharedReading[]> SharedReadingsAsync(HashSet<ulong> owners, CancellationToken ct = default)
    {
        if (owners.Count > CommonReadingRules.BatchSize + 1 || owners.Contains(0))
            throw new ArgumentException("Nieprawidłowy zakres porównania.");
        if (owners.Count == 0)
            return Task.FromResult(Array.Empty<SharedReading>());
        return postgres is null ? Task.FromResult(store.Read(d => d.Books.Where(b => owners.Contains(b.Owner) && CommonReadingRules.ActiveStatus(b.Status)).Select(SharedReading.From).ToArray())) : postgres.SharedReadingsAsync(owners, ct);
    }
    public Task<List<Book>> AllAsync(CancellationToken ct = default) => postgres is null ? Task.FromResult(store.Read(d => d.Books)) : postgres.AllAsync(ct);
}
