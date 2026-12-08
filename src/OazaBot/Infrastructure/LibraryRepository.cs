using System.Globalization;
using System.Text.Json;
using Npgsql;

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

public sealed class PostgresLibraryRepository(string connectionString, ulong guildId)
{
    private readonly string _scope = guildId.ToString(CultureInfo.InvariantCulture);
    private static string Owner(ulong id) => id.ToString(CultureInfo.InvariantCulture);
    private static Book Decode(string payload) => JsonSerializer.Deserialize<Book>(payload) ?? throw new InvalidDataException("Invalid library row.");
    private static NpgsqlCommand Command(NpgsqlConnection db, NpgsqlTransaction? tx, string sql, params (string Name, object Value)[] parameters)
    {
        var cmd = new NpgsqlCommand(sql, db, tx) { CommandTimeout = 15 };
        foreach (var p in parameters)
            cmd.Parameters.AddWithValue(p.Name, p.Value);
        return cmd;
    }
    internal static void Validate(ulong owner, CommunityData data)
    {
        if (data.Books.Any(b => b.Owner != owner || b.Id <= 0) || data.Books.Select(b => b.Id).Distinct().Count() != data.Books.Count || data.NextId <= data.Books.Select(b => b.Id).DefaultIfEmpty(0).Max())
            throw new InvalidDataException("Invalid owner library transaction.");
        if (data.Books.Count > 5000)
            throw new ArgumentException("Limit 5000 książek.");
    }
    private async Task<List<Book>> LoadAsync(NpgsqlConnection db, NpgsqlTransaction? tx, ulong owner, CancellationToken ct)
    {
        await using var cmd = Command(db, tx, "SELECT payload FROM oazabot_library_v2 WHERE scope=@scope AND owner=@owner ORDER BY id", ("scope", _scope), ("owner", Owner(owner)));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var result = new List<Book>();
        while (await reader.ReadAsync(ct))
            result.Add(Decode(reader.GetString(0)));
        if (result.Any(b => b.Owner != owner))
            throw new InvalidDataException("Library row owner mismatch.");
        return result;
    }
    public async Task<Book?> GetAsync(ulong owner, int id, CancellationToken ct = default)
    {
        await using var db = new NpgsqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var cmd = Command(db, null, "SELECT payload FROM oazabot_library_v2 WHERE scope=@scope AND owner=@owner AND id=@id", ("scope", _scope), ("owner", Owner(owner)), ("id", id));
        if (await cmd.ExecuteScalarAsync(ct) is not string payload)
            return null;
        var result = Decode(payload);
        if (result.Owner != owner || result.Id != id)
            throw new InvalidDataException("Library row mismatch.");
        return result;
    }
    public async Task<T> ReadAsync<T>(ulong owner, Func<CommunityData, T> read, CancellationToken ct = default)
    {
        await using var db = new NpgsqlConnection(connectionString);
        await db.OpenAsync(ct);
        var books = await LoadAsync(db, null, owner, ct);
        return read(new CommunityData { Books = books, NextId = books.Select(b => b.Id).DefaultIfEmpty(0).Max() + 1 });
    }
    public async Task<T> ChangeAsync<T>(ulong owner, Func<CommunityData, T> change, CancellationToken ct = default)
    {
        await using var db = new NpgsqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        (string Name, object Value)[] parameters = [("scope", _scope), ("owner", Owner(owner))];
        await using (var ensure = Command(db, tx, "INSERT INTO oazabot_library_owners_v2(scope,owner,next_id) SELECT @scope,@owner,GREATEST(1,COALESCE((payload::jsonb->>'NextId')::int,1)) FROM oazabot_state_v1 WHERE scope=@scope ON CONFLICT DO NOTHING", parameters))
            await ensure.ExecuteNonQueryAsync(ct);
        int nextId;
        await using (var claim = Command(db, tx, "SELECT next_id FROM oazabot_library_owners_v2 WHERE scope=@scope AND owner=@owner FOR UPDATE", parameters))
            nextId = (int)(await claim.ExecuteScalarAsync(ct) ?? throw new InvalidDataException("Missing library owner."));
        var previous = await LoadAsync(db, tx, owner, ct);
        var local = new CommunityData { Books = new(previous), NextId = nextId };
        var result = change(local);
        Validate(owner, local);
        var old = previous.ToDictionary(b => b.Id);
        await using var batch = new NpgsqlBatch(db, tx) { Timeout = 15 };
        void Add(string sql, params (string Name, object Value)[] args)
        {
            var command = new NpgsqlBatchCommand(sql);
            foreach (var p in parameters.Concat(args))
                command.Parameters.AddWithValue(p.Name, p.Value);
            batch.BatchCommands.Add(command);
        }
        foreach (var b in local.Books)
        {
            if (old.Remove(b.Id, out var prior) && b == prior)
                continue;
            Add("INSERT INTO oazabot_library_v2(scope,owner,id,payload) VALUES(@scope,@owner,@id,@payload) ON CONFLICT(scope,owner,id) DO UPDATE SET payload=EXCLUDED.payload", ("id", b.Id), ("payload", JsonSerializer.Serialize(b)));
        }
        foreach (var id in old.Keys)
            Add("DELETE FROM oazabot_library_v2 WHERE scope=@scope AND owner=@owner AND id=@id", ("id", id));
        if (local.NextId != nextId)
            Add("UPDATE oazabot_library_owners_v2 SET next_id=@next WHERE scope=@scope AND owner=@owner", ("next", local.NextId));
        if (batch.BatchCommands.Count > 0)
            await batch.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
    public async Task<ReadingTotals> TotalsAsync(HashSet<ulong> owners, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        if (owners.Count == 0)
            return new(0, 0, 0);
        await using var db = new NpgsqlConnection(connectionString);
        await db.OpenAsync(ct);
        // Only aggregate explicitly selected owners. Do not materialize other readers' private libraries.
        await using var cmd = Command(db, null, """
            SELECT count(DISTINCT owner),count(*),COALESCE(sum((b->>'Pages')::bigint),0)::bigint
            FROM (SELECT owner,payload::jsonb AS b FROM oazabot_library_v2 WHERE scope=@scope AND owner=ANY(@owners)) s
            WHERE b->>'Status'='przeczytana' AND substring(b->>'Finished',1,10) BETWEEN @start AND @end
            AND substring(b->>'Finished',1,10) <> '0001-01-01'
            """, ("scope", _scope), ("owners", owners.Select(Owner).ToArray()), ("start", start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("end", end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new(checked((int)reader.GetInt64(0)), reader.GetInt64(1), reader.GetInt64(2));
    }
    public async Task<ReadingTrendBucket[]> TrendsAsync(HashSet<ulong> owners, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        ReadingTrendRules.ValidatePeriod(start, end);
        if (owners.Count < ReadingTrendRules.MinimumReaders)
            return [];
        await using var db = new NpgsqlConnection(connectionString);
        await db.OpenAsync(ct);
        // Return only aggregate buckets that satisfy the distinct-reader threshold.
        await using var cmd = Command(db, null, """
            WITH selected AS MATERIALIZED (
                SELECT owner,substring(b->>'Finished',1,7) AS month,
                    lower(btrim(b->>'Title')) AS title,lower(btrim(b->>'Author')) AS author
                FROM (SELECT owner,payload::jsonb AS b FROM oazabot_library_v2 WHERE scope=@scope AND owner=ANY(@owners)) s
                WHERE b->>'Status'='przeczytana' AND substring(b->>'Finished',1,10) BETWEEN @start AND @end
                    AND substring(b->>'Finished',1,10)<>'0001-01-01'
            ), months AS (
                SELECT 'month'::text AS kind,month AS label,NULL::text AS author,count(DISTINCT owner) AS readers,count(*) AS books
                FROM selected GROUP BY month HAVING count(DISTINCT owner)>=5
            ), titles AS (
                SELECT 'book'::text AS kind,title AS label,author,count(DISTINCT owner) AS readers,count(*) AS books
                FROM selected WHERE title<>'' AND author<>'' GROUP BY title,author HAVING count(DISTINCT owner)>=5
                ORDER BY readers DESC,title,author LIMIT 10
            ), authors AS (
                SELECT 'author'::text AS kind,author AS label,NULL::text AS author,count(DISTINCT owner) AS readers,count(*) AS books
                FROM selected WHERE author<>'' GROUP BY author HAVING count(DISTINCT owner)>=5
                ORDER BY readers DESC,label LIMIT 10
            )
            SELECT * FROM months UNION ALL SELECT * FROM titles UNION ALL SELECT * FROM authors
            """, ("scope", _scope), ("owners", owners.Select(Owner).ToArray()),
                ("start", start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("end", end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var result = new List<ReadingTrendBucket>();
        while (await reader.ReadAsync(ct))
        {
            var count = reader.GetInt64(3);
            if (count < ReadingTrendRules.MinimumReaders)
                continue;
            result.Add(new(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), count, reader.GetInt64(4)));
        }
        return result.ToArray();
    }
    public async Task<SharedReading[]> SharedReadingsAsync(HashSet<ulong> owners, CancellationToken ct = default)
    {
        if (owners.Count > CommonReadingRules.BatchSize + 1 || owners.Contains(0))
            throw new ArgumentException("Nieprawidłowy zakres porównania.");
        if (owners.Count == 0)
            return [];
        await using var db = new NpgsqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var cmd = Command(db, null, """
            SELECT owner,b->>'Title',b->>'Author',b->>'Isbn',b->>'Status'
            FROM (SELECT owner,payload::jsonb AS b FROM oazabot_library_v2 WHERE scope=@scope AND owner=ANY(@owners)) s
            WHERE b->>'Status' IN ('planowana','czytana','przeczytana')
            ORDER BY owner,b->>'Title'
            """, ("scope", _scope), ("owners", owners.Select(Owner).ToArray()));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var result = new List<SharedReading>();
        while (await reader.ReadAsync(ct))
        {
            var owner = ulong.Parse(reader.GetString(0), CultureInfo.InvariantCulture);
            if (!owners.Contains(owner))
                throw new InvalidDataException("Library row owner mismatch.");
            result.Add(new(owner, reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetString(4)));
        }
        return result.ToArray();
    }
    public async Task<List<Book>> AllAsync(CancellationToken ct = default)
    {
        await using var db = new NpgsqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var cmd = Command(db, null, "SELECT payload FROM oazabot_library_v2 WHERE scope=@scope ORDER BY owner,id", ("scope", _scope));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var result = new List<Book>();
        while (await reader.ReadAsync(ct))
            result.Add(Decode(reader.GetString(0)));
        return result;
    }
}
