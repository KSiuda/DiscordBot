using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace OazaBot.Infrastructure;

// Transitional persistence adapter: one active writer per guild; separate rows for large collections.
// The existing application services still use snapshots. No cross-guild data is imported implicitly.
public sealed class PostgresCommunityPersistence(string connectionString,ulong guildId)
{
    private readonly string _scope=guildId.ToString(CultureInfo.InvariantCulture);
    private readonly DbContextOptions<StorageContext> _options=new DbContextOptionsBuilder<StorageContext>()
        .UseNpgsql(connectionString,o=>o.CommandTimeout(30)).Options;
    private long _revision;
    private bool _initialized;
    private StorageContext Context()=>new(_options);
    private static string Encode<T>(T value)=>JsonSerializer.Serialize(value);
    private static T Decode<T>(string value) where T:class=>JsonSerializer.Deserialize<T>(value)??throw new InvalidDataException("Invalid PostgreSQL payload.");

    public CommunityData Load(string legacyPath,bool importLegacy,string? legacyChannelsPath=null)
    {
        using var db=Context();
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
            """);
        using var tx=db.Database.BeginTransaction(System.Data.IsolationLevel.RepeatableRead);
        var state=db.States.AsNoTracking().SingleOrDefault(x=>x.Scope==_scope);
        if(state is null){
            if((File.Exists(legacyPath)||File.Exists(legacyChannelsPath))&&!importLegacy)throw new InvalidOperationException("Legacy JSON exists. Back it up and explicitly enable Storage:ImportLegacyJson.");
            var initial=importLegacy&&File.Exists(legacyPath)
                ? Decode<CommunityData>(File.ReadAllText(legacyPath))
                : new CommunityData();
            if(importLegacy&&!File.Exists(legacyPath)&&!File.Exists(legacyChannelsPath))throw new FileNotFoundException("Legacy storage not found; import stopped.");
            if(importLegacy&&File.Exists(legacyChannelsPath))initial.EnabledChannels=Decode<HashSet<ulong>>(File.ReadAllText(legacyChannelsPath!));
            Validate(initial);
            db.States.Add(new StateRow{Scope=_scope,Revision=1,Payload=Core(initial)});
            db.SaveChanges();db.Items.AddRange(Rows(initial));db.SaveChanges();tx.Commit();
            _revision=1;_initialized=true;return initial;
        }
        var result=Decode<CommunityData>(state.Payload);
        result.Books.Clear();result.Reminders.Clear();result.ReminderDeliveries.Clear();
        foreach(var row in db.Items.AsNoTracking().Where(x=>x.Scope==_scope).OrderBy(x=>x.Id)){
            switch(row.Kind){
                case "book":result.Books.Add(Decode<Book>(row.Payload));break;
                case "reminder":result.Reminders.Add(Decode<Reminder>(row.Payload));break;
                case "delivery":result.ReminderDeliveries.Add(Decode<ReminderDelivery>(row.Payload));break;
                default:throw new InvalidDataException("Unknown item kind.");
            }
        }
        Validate(result);tx.Commit();_revision=state.Revision;_initialized=true;return result;
    }
    private static void Validate(CommunityData d)
    {
        var ids=d.Books.Select(x=>x.Id).Concat(d.Reminders.Select(x=>x.Id)).Concat(d.ReminderDeliveries.Select(x=>x.Id)).Concat(d.Proposals.Select(x=>x.Id)).ToArray();
        if(ids.Any(x=>x<=0)||ids.Distinct().Count()!=ids.Length||d.NextId<=ids.DefaultIfEmpty(0).Max())throw new InvalidDataException("Invalid identifiers in storage; migration stopped.");
    }
    private static string Core(CommunityData data)
    {
        return Encode(data.Snapshot(includeItems:false));
    }
    private ItemRow Row<T>(string kind,int id,ulong owner,T value)=>new(){Scope=_scope,Kind=kind,Id=id,Owner=owner.ToString(CultureInfo.InvariantCulture),Payload=Encode(value)};
    private IEnumerable<ItemRow> Rows(CommunityData data)=>data.Books.Select(x=>Row("book",x.Id,x.Owner,x))
        .Concat(data.Reminders.Select(x=>Row("reminder",x.Id,x.Owner,x)))
        .Concat(data.ReminderDeliveries.Select(x=>Row("delivery",x.Id,x.Owner,x)));
    private void Delta<T>(StorageContext db,string kind,IReadOnlyCollection<T> old,IReadOnlyCollection<T> next,Func<T,int> id,Func<T,ulong> owner)
    {
        if(old.Count==next.Count&&old.SequenceEqual(next))return;
        var previous=old.ToDictionary(id);
        foreach(var x in next){
            if(previous.Remove(id(x),out var before)){
                if(!EqualityComparer<T>.Default.Equals(x,before))db.Items.Update(Row(kind,id(x),owner(x),x));
            }else db.Items.Add(Row(kind,id(x),owner(x),x));
        }
        foreach(var key in previous.Keys)db.Items.Remove(new ItemRow{Scope=_scope,Kind=kind,Id=key});
    }
    public void Save(CommunityData old,CommunityData next)
    {
        if(!_initialized)throw new InvalidOperationException("Storage is not initialized.");
        using var db=Context();using var tx=db.Database.BeginTransaction();
        // Compare and advance the revision before changing any rows. A stale writer must fail closed.
        var revision=_revision+1;var payload=Core(next);
        var changed=db.Database.ExecuteSqlInterpolated($"UPDATE oazabot_state_v1 SET revision={revision},payload={payload} WHERE scope={_scope} AND revision={_revision}");
        if(changed!=1)throw new DbUpdateConcurrencyException("Storage revision changed; stop duplicate bot instances and restart.");
        Delta(db,"book",old.Books,next.Books,x=>x.Id,x=>x.Owner);
        Delta(db,"reminder",old.Reminders,next.Reminders,x=>x.Id,x=>x.Owner);
        Delta(db,"delivery",old.ReminderDeliveries,next.ReminderDeliveries,x=>x.Id,x=>x.Owner);
        db.SaveChanges();tx.Commit();_revision=revision;
    }
    public bool Probe()
    {
        try{using var db=Context();return _initialized&&db.States.AsNoTracking().Any(x=>x.Scope==_scope&&x.Revision==_revision);}
        catch{return false;}
    }
    private sealed class StateRow{public string Scope{get;set;}="";public long Revision{get;set;}public string Payload{get;set;}="";}
    private sealed class ItemRow{public string Scope{get;set;}="";public string Kind{get;set;}="";public int Id{get;set;}public string Owner{get;set;}="";public string Payload{get;set;}="";}
    private sealed class StorageContext(DbContextOptions<StorageContext> options):DbContext(options)
    {
        public DbSet<StateRow> States=>Set<StateRow>();public DbSet<ItemRow> Items=>Set<ItemRow>();
        protected override void OnModelCreating(ModelBuilder b){
            b.Entity<StateRow>(e=>{e.ToTable("oazabot_state_v1");e.HasKey(x=>x.Scope);e.Property(x=>x.Scope).HasColumnName("scope");e.Property(x=>x.Revision).HasColumnName("revision");e.Property(x=>x.Payload).HasColumnName("payload");});
            b.Entity<ItemRow>(e=>{e.ToTable("oazabot_items_v1");e.HasKey(x=>new{x.Scope,x.Kind,x.Id});e.Property(x=>x.Scope).HasColumnName("scope");e.Property(x=>x.Kind).HasColumnName("kind");e.Property(x=>x.Id).HasColumnName("id").ValueGeneratedNever();e.Property(x=>x.Owner).HasColumnName("owner");e.Property(x=>x.Payload).HasColumnName("payload");});
        }
    }
}
