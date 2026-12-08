using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace OazaBot.Infrastructure.Persistence;

// Transitional persistence adapter: one active writer per guild; separate rows for large collections.
// The existing application services still use snapshots. No cross-guild data is imported implicitly.
public sealed class PostgresCommunityPersistence(string connectionString, ulong guildId, bool separateLibrary = false)
{
    private readonly string _scope = guildId.ToString(CultureInfo.InvariantCulture);
    private readonly DbContextOptions<StorageContext> _options = new DbContextOptionsBuilder<StorageContext>()
        .UseNpgsql(connectionString, o => o.CommandTimeout(30)).Options;
    private long _revision;
    private bool _initialized;
    private StorageContext Context() => new(_options);
    private static string Encode<T>(T value) => JsonSerializer.Serialize(value);
    private static T Decode<T>(string value) where T : class => JsonSerializer.Deserialize<T>(value) ?? throw new InvalidDataException("Invalid PostgreSQL payload.");

    private void EnsureSchema(StorageContext db)
    {
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS oazabot_state_v1 (
                scope text PRIMARY KEY, revision bigint NOT NULL, payload text NOT NULL
            );
            CREATE TABLE IF NOT EXISTS oazabot_items_v1 (
                scope text NOT NULL REFERENCES oazabot_state_v1(scope), kind text NOT NULL,
                id integer NOT NULL, owner text NOT NULL, payload text NOT NULL,
                PRIMARY KEY(scope,kind,id)
            );
            CREATE INDEX IF NOT EXISTS oazabot_items_v1_owner ON oazabot_items_v1(scope,kind,owner);
            CREATE TABLE IF NOT EXISTS oazabot_social_v1 (scope text PRIMARY KEY REFERENCES oazabot_state_v1(scope) ON DELETE CASCADE,payload text NOT NULL);
            CREATE TABLE IF NOT EXISTS oazabot_social_parts_v2 (scope text NOT NULL REFERENCES oazabot_state_v1(scope) ON DELETE CASCADE,kind text NOT NULL,payload text NOT NULL,PRIMARY KEY(scope,kind));
            CREATE TABLE IF NOT EXISTS oazabot_bingo_v1 (scope text NOT NULL REFERENCES oazabot_state_v1(scope) ON DELETE CASCADE,board integer NOT NULL,owner text NOT NULL,cell integer NOT NULL,payload text NOT NULL,PRIMARY KEY(scope,board,owner,cell));
            """);
        if (separateLibrary)
            db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS oazabot_library_owners_v2 (
                scope text NOT NULL REFERENCES oazabot_state_v1(scope), owner text NOT NULL, next_id integer NOT NULL,
                PRIMARY KEY(scope,owner)
            );
            CREATE TABLE IF NOT EXISTS oazabot_library_v2 (
                scope text NOT NULL, owner text NOT NULL, id integer NOT NULL, payload text NOT NULL,
                PRIMARY KEY(scope,owner,id), FOREIGN KEY(scope,owner) REFERENCES oazabot_library_owners_v2(scope,owner)
            );
            """);
    }
    public CommunityData Load(string legacyPath, bool importLegacy, string? legacyChannelsPath = null)
    {
        using var db = Context();
        EnsureSchema(db);
        using var tx = db.Database.BeginTransaction(System.Data.IsolationLevel.RepeatableRead);
        var state = db.States.AsNoTracking().SingleOrDefault(x => x.Scope == _scope);
        if (state is null)
        {
            if ((File.Exists(legacyPath) || File.Exists(legacyChannelsPath)) && !importLegacy)
                throw new InvalidOperationException("Legacy JSON exists. Back it up and explicitly enable Storage:ImportLegacyJson.");
            var initial = importLegacy && File.Exists(legacyPath)
                ? Decode<CommunityData>(File.ReadAllText(legacyPath))
                : new CommunityData();
            if (importLegacy && !File.Exists(legacyPath) && !File.Exists(legacyChannelsPath))
                throw new FileNotFoundException("Legacy storage not found; import stopped.");
            if (importLegacy && File.Exists(legacyChannelsPath))
                initial.EnabledChannels = Decode<HashSet<ulong>>(File.ReadAllText(legacyChannelsPath!));
            InsertInitial(db, initial, null);
            tx.Commit();
            _revision = 1;
            _initialized = true;
            return initial;
        }
        if (separateLibrary)
        {
            // A marker makes an older application fail closed instead of silently ignoring v2 libraries.
            var migrated = db.Items.AsNoTracking().Any(x => x.Scope == _scope && x.Kind == "library-v2");
            if (!migrated)
            {
                db.Database.ExecuteSqlInterpolated($"INSERT INTO oazabot_library_owners_v2(scope,owner,next_id) SELECT scope,owner,GREATEST(MAX(id)+1,{Decode<CommunityData>(state.Payload).NextId}) FROM oazabot_items_v1 WHERE scope={_scope} AND kind='book' GROUP BY scope,owner");
                db.Database.ExecuteSqlInterpolated($"INSERT INTO oazabot_library_v2(scope,owner,id,payload) SELECT scope,owner,id,payload FROM oazabot_items_v1 WHERE scope={_scope} AND kind='book'");
                db.Database.ExecuteSqlInterpolated($"DELETE FROM oazabot_items_v1 WHERE scope={_scope} AND kind='book'");
                db.Items.Add(new ItemRow { Scope = _scope, Kind = "library-v2", Id = 0, Owner = "", Payload = "{}" });
                state.Revision++;
                db.States.Update(state);
                db.SaveChanges();
            }
        }
        var result = Decode<CommunityData>(state.Payload);
        result.Books.Clear();
        result.Reminders.Clear();
        result.ReminderDeliveries.Clear();
        foreach (var row in db.Items.AsNoTracking().Where(x => x.Scope == _scope).OrderBy(x => x.Id))
        {
            switch (row.Kind)
            {
                case "book" when !separateLibrary:
                    result.Books.Add(Decode<Book>(row.Payload));
                    break;
                case "library-v2" when separateLibrary:
                    break;
                case "social-v1":
                case "social-v2":
                    break;
                case "reminder":
                    result.Reminders.Add(Decode<Reminder>(row.Payload));
                    break;
                case "delivery":
                    result.ReminderDeliveries.Add(Decode<ReminderDelivery>(row.Payload));
                    break;
                default:
                    throw new InvalidDataException("Unknown item kind.");
            }
        }
        var partitioned = db.Items.AsNoTracking().Any(x => x.Scope == _scope && x.Kind == "social-v2");
        if (partitioned)
            result.Social = SocialPartitions.Decode(db.SocialParts.AsNoTracking().Where(x => x.Scope == _scope).AsEnumerable().ToDictionary(x => x.Kind, x => x.Payload));
        else
        {
            var social = db.Social.AsNoTracking().SingleOrDefault(x => x.Scope == _scope);
            if (social is not null)
            {
                result.Social = Decode<SocialData>(social.Payload);
                db.SocialParts.AddRange(SocialPartitions.Encode(result.Social).Select(x => new SocialPartRow { Scope = _scope, Kind = x.Key, Payload = x.Value }));
                db.Items.Add(new ItemRow { Scope = _scope, Kind = "social-v2", Id = 0, Owner = "", Payload = "{}" });
                db.Social.Remove(social);
                state.Revision++;
                db.States.Update(state);
                db.SaveChanges();
            }
        }
        result.Social.BingoEntries = db.Bingo.AsNoTracking().Where(x => x.Scope == _scope).AsEnumerable().Select(x => Decode<BingoEntry>(x.Payload)).ToList();
        Validate(result, separateLibrary);
        tx.Commit();
        _revision = state.Revision;
        _initialized = true;
        return result;
    }
    private void InsertInitial(StorageContext db, CommunityData initial, Dictionary<ulong, int>? counters)
    {
        Validate(initial, separateLibrary);
        db.States.Add(new StateRow { Scope = _scope, Revision = 1, Payload = Core(initial) });
        db.SaveChanges();
        if (separateLibrary)
        {
            var owners = initial.Books.GroupBy(x => x.Owner).ToDictionary(g => g.Key, g => Math.Max(initial.NextId, g.Max(x => x.Id) + 1));
            if (counters is not null)
                foreach (var entry in counters)
                {
                    if (entry.Value <= 0)
                        throw new InvalidDataException("Invalid library counter.");
                    owners[entry.Key] = Math.Max(owners.GetValueOrDefault(entry.Key), entry.Value);
                }
            db.LibraryOwners.AddRange(owners.Select(x => new LibraryOwnerRow { Scope = _scope, Owner = x.Key.ToString(CultureInfo.InvariantCulture), NextId = x.Value }));
            db.SaveChanges();
            // Chunk inserts to cap EF change tracking during a large restore.
            foreach (var group in initial.Books.Chunk(5000))
            {
                db.Library.AddRange(group.Select(x => new LibraryRow { Scope = _scope, Owner = x.Owner.ToString(CultureInfo.InvariantCulture), Id = x.Id, Payload = Encode(x) }));
                db.SaveChanges();
                db.ChangeTracker.Clear();
            }
            initial.Books.Clear();
            db.Items.Add(new ItemRow { Scope = _scope, Kind = "library-v2", Id = 0, Owner = "", Payload = "{}" });
        }
        db.Items.AddRange(Rows(initial));
        if (HasSocial(initial.Social))
        {
            db.Items.Add(new ItemRow { Scope = _scope, Kind = "social-v2", Id = 0, Owner = "", Payload = "{}" });
            db.SocialParts.AddRange(SocialPartitions.Encode(initial.Social).Select(x => new SocialPartRow { Scope = _scope, Kind = x.Key, Payload = x.Value }));
            db.Bingo.AddRange(initial.Social.BingoEntries.Select(Bingo));
        }
        db.SaveChanges();
    }
    public void Restore(CommunityBackup backup)
    {
        if (!separateLibrary || backup.GuildId != guildId || backup.Version is not (1 or 2))
            throw new InvalidDataException("Backup does not match the destination guild or schema.");
        using var db = Context();
        EnsureSchema(db);
        using var tx = db.Database.BeginTransaction();
        if (db.States.Any(x => x.Scope == _scope))
            throw new InvalidOperationException("Restore requires an empty destination guild scope; existing data is not overwritten.");
        var initial = backup.Community.Snapshot();
        initial.EnabledChannels = new(backup.Channels);
        InsertInitial(db, initial, backup.LibraryNextIds);
        tx.Commit();
    }
    public async Task<CommunityBackup> ExportAsync(CancellationToken ct = default)
    {
        await using var db = Context();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var state = await db.States.AsNoTracking().SingleAsync(x => x.Scope == _scope, ct);
        var result = Decode<CommunityData>(state.Payload);
        result.Books.Clear();
        result.Reminders.Clear();
        result.ReminderDeliveries.Clear();
        await foreach (var row in db.Items.AsNoTracking().Where(x => x.Scope == _scope).OrderBy(x => x.Id).AsAsyncEnumerable().WithCancellation(ct))
        {
            switch (row.Kind)
            {
                case "book" when !separateLibrary:
                    result.Books.Add(Decode<Book>(row.Payload));
                    break;
                case "reminder":
                    result.Reminders.Add(Decode<Reminder>(row.Payload));
                    break;
                case "delivery":
                    result.ReminderDeliveries.Add(Decode<ReminderDelivery>(row.Payload));
                    break;
                case "library-v2" when separateLibrary:
                    break;
                case "social-v1":
                case "social-v2":
                    break;
                default:
                    throw new InvalidDataException("Unknown item kind.");
            }
        }
        var partitioned = await db.Items.AsNoTracking().AnyAsync(x => x.Scope == _scope && x.Kind == "social-v2", ct);
        if (partitioned)
        {
            var parts = await db.SocialParts.AsNoTracking().Where(x => x.Scope == _scope).ToDictionaryAsync(x => x.Kind, x => x.Payload, ct);
            result.Social = SocialPartitions.Decode(parts);
        }
        else
        {
            var social = await db.Social.AsNoTracking().SingleOrDefaultAsync(x => x.Scope == _scope, ct);
            if (social is not null)
                result.Social = Decode<SocialData>(social.Payload);
        }
        await foreach (var row in db.Bingo.AsNoTracking().Where(x => x.Scope == _scope).AsAsyncEnumerable().WithCancellation(ct))
            result.Social.BingoEntries.Add(Decode<BingoEntry>(row.Payload));
        Dictionary<ulong, int>? counters = null;
        if (separateLibrary)
        {
            counters = new();
            await foreach (var row in db.LibraryOwners.AsNoTracking().Where(x => x.Scope == _scope).AsAsyncEnumerable().WithCancellation(ct))
                counters.Add(ulong.Parse(row.Owner, CultureInfo.InvariantCulture), row.NextId);
            await foreach (var row in db.Library.AsNoTracking().Where(x => x.Scope == _scope).AsAsyncEnumerable().WithCancellation(ct))
                result.Books.Add(Decode<Book>(row.Payload));
        }
        await tx.CommitAsync(ct);
        return new CommunityBackup(2, guildId, DateTimeOffset.UtcNow, result, result.EnabledChannels.Order().ToArray(), counters);
    }
    private static void Validate(CommunityData d, bool separateLibrary = false)
    {
        if (separateLibrary && d.Books.Any(x => x.Id <= 0))
            throw new InvalidDataException("Invalid library IDs.");
        if (separateLibrary && d.Books.GroupBy(x => (x.Owner, x.Id)).Any(g => g.Count() != 1))
            throw new InvalidDataException("Duplicate owner book IDs.");
        var ids = (separateLibrary ? Enumerable.Empty<int>() : d.Books.Select(x => x.Id)).Concat(d.Reminders.Select(x => x.Id)).Concat(d.ReminderDeliveries.Select(x => x.Id)).Concat(d.Proposals.Select(x => x.Id)).Concat(d.Social.Buddies.Select(x => x.Id)).Concat(d.Social.Boards.Select(x => x.Id)).Concat(d.Social.Challenges.Select(x => x.Id)).Concat(d.Social.NextReadPolls.Select(x => x.Id)).ToArray();
        if (ids.Any(x => x <= 0) || ids.Distinct().Count() != ids.Length || d.NextId <= ids.DefaultIfEmpty(0).Max())
            throw new InvalidDataException("Invalid identifiers in storage; migration stopped.");
    }
    private static string Core(CommunityData data)
    {
        return Encode(data.Snapshot(includeItems: false, includeSocial: false));
    }
    private static bool HasSocial(SocialData d) => d.ContestWatch is not null || d.Profiles.Count + d.Buddies.Count + d.BuddyMembers.Count + d.Boards.Count + d.BingoEntries.Count + d.Challenges.Count + d.ChallengeMembers.Count + d.NextReadPolls.Count + d.JournalPublications.Count > 0;
    private BingoRow Bingo(BingoEntry e) => new() { Scope = _scope, Board = e.Board, Owner = e.Owner.ToString(CultureInfo.InvariantCulture), Cell = e.Cell, Payload = Encode(e) };
    private async Task SaveSocialAsync(StorageContext db, SocialData old, SocialData next, CancellationToken ct)
    {
        if (ReferenceEquals(old, next))
            return;
        var changes = SocialPartitions.Changed(old, next);
        // First social write creates all partitions, subsequent writes touch only changed aggregates.
        var initialized = await db.Items.AsNoTracking().AnyAsync(x => x.Scope == _scope && x.Kind == "social-v2", ct);
        if (!initialized)
        {
            changes = SocialPartitions.Encode(next);
            db.Items.Add(new ItemRow { Scope = _scope, Kind = "social-v2", Id = 0, Owner = "", Payload = "{}" });
        }
        foreach (var part in changes)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO oazabot_social_parts_v2(scope,kind,payload) VALUES({_scope},{part.Key},{part.Value}) ON CONFLICT(scope,kind) DO UPDATE SET payload=EXCLUDED.payload", ct);
        if (old.BingoEntries.Count == next.BingoEntries.Count && old.BingoEntries.SequenceEqual(next.BingoEntries))
            return;
        var previous = old.BingoEntries.ToDictionary(e => (e.Board, e.Owner, e.Cell));
        foreach (var e in next.BingoEntries)
        {
            if (previous.Remove((e.Board, e.Owner, e.Cell), out var before))
            {
                if (before != e)
                    db.Bingo.Update(Bingo(e));
            }
            else
                db.Bingo.Add(Bingo(e));
        }
        foreach (var key in previous.Keys)
            db.Bingo.Remove(new BingoRow { Scope = _scope, Board = key.Board, Owner = key.Owner.ToString(CultureInfo.InvariantCulture), Cell = key.Cell });
    }
    private ItemRow Row<T>(string kind, int id, ulong owner, T value) => new() { Scope = _scope, Kind = kind, Id = id, Owner = owner.ToString(CultureInfo.InvariantCulture), Payload = Encode(value) };
    private IEnumerable<ItemRow> Rows(CommunityData data) => data.Books.Select(x => Row("book", x.Id, x.Owner, x))
        .Concat(data.Reminders.Select(x => Row("reminder", x.Id, x.Owner, x)))
        .Concat(data.ReminderDeliveries.Select(x => Row("delivery", x.Id, x.Owner, x)));
    private void Delta<T>(StorageContext db, string kind, IReadOnlyCollection<T> old, IReadOnlyCollection<T> next, Func<T, int> id, Func<T, ulong> owner)
    {
        if (old.Count == next.Count && old.SequenceEqual(next))
            return;
        var previous = old.ToDictionary(id);
        foreach (var x in next)
        {
            if (previous.Remove(id(x), out var before))
            {
                if (!EqualityComparer<T>.Default.Equals(x, before))
                    db.Items.Update(Row(kind, id(x), owner(x), x));
            }
            else
                db.Items.Add(Row(kind, id(x), owner(x), x));
        }
        foreach (var key in previous.Keys)
            db.Items.Remove(new ItemRow { Scope = _scope, Kind = kind, Id = key });
    }
    public async Task SaveAsync(CommunityData old, CommunityData next, CancellationToken ct = default, ulong? eraseLibraryOwner = null)
    {
        if (!_initialized)
            throw new InvalidOperationException("Storage is not initialized.");
        if (separateLibrary && (old.Books.Count != 0 || next.Books.Count != 0))
            throw new InvalidOperationException("Use the owner-scoped library repository.");
        await using var db = Context();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Compare and advance the revision before changing any rows. A stale writer must fail closed.
        var revision = _revision + 1;
        var payload = Core(next);
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE oazabot_state_v1 SET revision={revision},payload={payload} WHERE scope={_scope} AND revision={_revision}", ct);
        if (changed != 1)
            throw new DbUpdateConcurrencyException("Storage revision changed; stop duplicate bot instances and restart.");
        Delta(db, "book", old.Books, next.Books, x => x.Id, x => x.Owner);
        Delta(db, "reminder", old.Reminders, next.Reminders, x => x.Id, x => x.Owner);
        Delta(db, "delivery", old.ReminderDeliveries, next.ReminderDeliveries, x => x.Id, x => x.Owner);
        await SaveSocialAsync(db, old.Social, next.Social, ct);
        if (separateLibrary && eraseLibraryOwner is { } owner)
        {
            // Serialize with the same per-owner lock used by normal library mutations.
            var key = owner.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE oazabot_library_owners_v2 SET next_id=next_id WHERE scope={_scope} AND owner={key}", ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM oazabot_library_v2 WHERE scope={_scope} AND owner={key}", ct);
            // Keep the high-water mark to prevent stale book IDs from referring to newly created books.
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(CancellationToken.None);
        Interlocked.Exchange(ref _revision, revision);
    }
    public bool Probe() => ProbeAsync().GetAwaiter().GetResult();
    public async Task<bool> ProbeAsync(CancellationToken ct = default)
    {
        try
        {
            await using var db = Context();
            var revision = Interlocked.Read(ref _revision);
            return _initialized && await db.States.AsNoTracking().AnyAsync(x => x.Scope == _scope && x.Revision == revision, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return false; }
    }
    private sealed class SocialPartRow
    {
        public string Scope { get; set; } = ""; public string Kind { get; set; } = ""; public string Payload { get; set; } = "";
    }
    private sealed class SocialRow
    {
        public string Scope { get; set; } = ""; public string Payload { get; set; } = "";
    }
    private sealed class BingoRow
    {
        public string Scope { get; set; } = ""; public int Board
        {
            get; set;
        }
        public string Owner { get; set; } = ""; public int Cell
        {
            get; set;
        }
        public string Payload { get; set; } = "";
    }
    private sealed class StateRow
    {
        public string Scope { get; set; } = ""; public long Revision
        {
            get; set;
        }
        public string Payload { get; set; } = "";
    }
    private sealed class ItemRow
    {
        public string Scope { get; set; } = ""; public string Kind { get; set; } = ""; public int Id
        {
            get; set;
        }
        public string Owner { get; set; } = ""; public string Payload { get; set; } = "";
    }
    private sealed class LibraryOwnerRow
    {
        public string Scope { get; set; } = ""; public string Owner { get; set; } = ""; public int NextId
        {
            get; set;
        }
    }
    private sealed class LibraryRow
    {
        public string Scope { get; set; } = ""; public string Owner { get; set; } = ""; public int Id
        {
            get; set;
        }
        public string Payload { get; set; } = "";
    }
    private sealed class StorageContext(DbContextOptions<StorageContext> options) : DbContext(options)
    {
        public DbSet<LibraryOwnerRow> LibraryOwners => Set<LibraryOwnerRow>(); public DbSet<LibraryRow> Library => Set<LibraryRow>();
        public DbSet<SocialPartRow> SocialParts => Set<SocialPartRow>();
        public DbSet<SocialRow> Social => Set<SocialRow>(); public DbSet<BingoRow> Bingo => Set<BingoRow>();
        public DbSet<StateRow> States => Set<StateRow>(); public DbSet<ItemRow> Items => Set<ItemRow>();
        protected override void OnModelCreating(ModelBuilder b)
        {
            b.Entity<LibraryOwnerRow>(e => { e.ToTable("oazabot_library_owners_v2"); e.HasKey(x => new { x.Scope, x.Owner }); e.Property(x => x.Scope).HasColumnName("scope"); e.Property(x => x.Owner).HasColumnName("owner"); e.Property(x => x.NextId).HasColumnName("next_id"); });
            b.Entity<LibraryRow>(e => { e.ToTable("oazabot_library_v2"); e.HasKey(x => new { x.Scope, x.Owner, x.Id }); e.Property(x => x.Scope).HasColumnName("scope"); e.Property(x => x.Owner).HasColumnName("owner"); e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever(); e.Property(x => x.Payload).HasColumnName("payload"); });
            b.Entity<SocialPartRow>(e => { e.ToTable("oazabot_social_parts_v2"); e.HasKey(x => new { x.Scope, x.Kind }); e.Property(x => x.Scope).HasColumnName("scope"); e.Property(x => x.Kind).HasColumnName("kind"); e.Property(x => x.Payload).HasColumnName("payload"); });
            b.Entity<SocialRow>(e => { e.ToTable("oazabot_social_v1"); e.HasKey(x => x.Scope); e.Property(x => x.Scope).HasColumnName("scope"); e.Property(x => x.Payload).HasColumnName("payload"); });
            b.Entity<BingoRow>(e => { e.ToTable("oazabot_bingo_v1"); e.HasKey(x => new { x.Scope, x.Board, x.Owner, x.Cell }); e.Property(x => x.Scope).HasColumnName("scope"); e.Property(x => x.Board).HasColumnName("board"); e.Property(x => x.Owner).HasColumnName("owner"); e.Property(x => x.Cell).HasColumnName("cell"); e.Property(x => x.Payload).HasColumnName("payload"); });
            b.Entity<StateRow>(e => { e.ToTable("oazabot_state_v1"); e.HasKey(x => x.Scope); e.Property(x => x.Scope).HasColumnName("scope"); e.Property(x => x.Revision).HasColumnName("revision"); e.Property(x => x.Payload).HasColumnName("payload"); });
            b.Entity<ItemRow>(e => { e.ToTable("oazabot_items_v1"); e.HasKey(x => new { x.Scope, x.Kind, x.Id }); e.Property(x => x.Scope).HasColumnName("scope"); e.Property(x => x.Kind).HasColumnName("kind"); e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever(); e.Property(x => x.Owner).HasColumnName("owner"); e.Property(x => x.Payload).HasColumnName("payload"); });
        }
    }
}
