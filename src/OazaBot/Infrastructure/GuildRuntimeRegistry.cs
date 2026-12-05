using Discord.WebSocket;
using OazaBot.Features.AutoThreads;
using System.Globalization;
using System.Threading.Channels;
namespace OazaBot.Infrastructure;

// Explicit allowlist, not public installation. Every guild has separate feature instances, sessions and storage.
public sealed class GuildRuntime
{
    public BotSettings Settings {get;}
    public CommunityStore Store {get;}
    public LibraryRepository Library {get;}
    public ChannelStore Channels {get;}
    public CommunityFeature Community {get;}
    public CatalogFeature Catalog {get;}
    public PanelFeature Panels {get;}
    public SocialFeature Social {get;}
    public AccessPanel Access {get;}
    public PrivacyFeature Privacy {get;}
    public PersonalErasureService Erasure {get;}
    public AutoThreadFeature AutoThreads {get;}
    public BotState State {get;}=new();
    public Channel<Func<Task>> ThreadQueue {get;}=Channel.CreateBounded<Func<Task>>(new BoundedChannelOptions(512){SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});
    public GuildRuntime(BotSettings settings,CommunityStore store,LibraryRepository library,ChannelStore channels,DiscordSocketClient client,BookCatalog catalog,ContestCatalog contests,BingoGraphic graphics,IHttpClientFactory factory,ILoggerFactory logs,PersonalOperationGate operations,ErasureLedger ledger)
    {
        Settings=settings;Store=store;Library=library;Channels=channels;
        Access=new(settings,store,logs.CreateLogger<AccessPanel>());
        Community=new(client,settings,store,library,channels,logs.CreateLogger<CommunityFeature>(),operations,ledger);
        Catalog=new(settings,catalog,store,library,factory,logs.CreateLogger<CatalogFeature>());
        Panels=new(settings,Community,store,library,channels,Catalog,logs.CreateLogger<PanelFeature>());
        Social=new(settings,store,library,contests,graphics,logs.CreateLogger<SocialFeature>());
        Erasure=new(settings.GuildId,store,operations,ledger,owner=>{Catalog.InvalidateOwner(owner);Panels.InvalidateOwner(owner);Social.InvalidateTotals();});
        Privacy=new(settings,store,library,logs.CreateLogger<PrivacyFeature>(),Erasure);
        AutoThreads=new(channels,store,settings,logs.CreateLogger<AutoThreadFeature>());
    }
}
public sealed class GuildRuntimeRegistry
{
    private Dictionary<ulong,GuildRuntime> _guilds=new();
    private readonly ulong _primary;
    private readonly ulong[] _configured;
    private readonly Func<Dictionary<ulong,GuildRuntime>> _initialize;
    private readonly SemaphoreSlim _initialization=new(1,1);
    public bool Initialized=>Volatile.Read(ref _guilds).Count==_configured.Length;
    public int ConfiguredCount=>_configured.Length;
    public IReadOnlyCollection<GuildRuntime> All=>Volatile.Read(ref _guilds).Values;
    public GuildRuntime? Find(ulong? id)=>id is {} guild?Volatile.Read(ref _guilds).GetValueOrDefault(guild):null;
    public static ulong[] ParseGuilds(ulong primary,string? additional)
    {
        var ids=new HashSet<ulong>{primary};
        foreach(var value in (additional??"").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            if(!ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out ulong id)||id==0)throw new InvalidOperationException("Invalid Discord:AdditionalGuildIds.");
            ids.Add(id);
        }
        if(primary==0||ids.Count>10)throw new InvalidOperationException("Configure between one and ten allowed guilds.");
        return ids.Order().ToArray();
    }
    public static ulong? DmGuild(string customId,ulong primary)
    {
        var p=customId.Split(':');
        if(p[0] is not ("remdm" or "clubdm"))return null;
        if(p.Length==3)return primary; // pre-0.5 components were created only for the primary guild.
        return p.Length==4&&ulong.TryParse(p[1],NumberStyles.None,CultureInfo.InvariantCulture,out var id)&&id!=0?id:null;
    }
    public GuildRuntime? FindDm(string customId)=>Find(DmGuild(customId,_primary));
    public GuildRuntimeRegistry(BotSettings primary,IConfiguration config,IHostEnvironment environment,DiscordSocketClient client,BookCatalog catalog,ContestCatalog contests,BingoGraphic graphics,IHttpClientFactory factory,ILoggerFactory logs,InteractionDispatcher dispatcher,ErasureLedger ledger)
    {
        _primary=primary.GuildId;
        var ids=ParseGuilds(_primary,config["Discord:AdditionalGuildIds"]);_configured=ids;
        var provider=config["Storage:Provider"]??"Json";
        if(provider is not ("Json" or "Postgres"))throw new InvalidOperationException("Unknown Storage:Provider.");
        if(ids.Length>1&&provider!="Postgres")throw new InvalidOperationException("Multi-guild requires PostgreSQL.");
        var connection=config.GetConnectionString("OazaBot");
        if(provider=="Postgres"&&string.IsNullOrWhiteSpace(connection))throw new InvalidOperationException("Set ConnectionStrings__OazaBot.");
        var import=config.GetValue<bool>("Storage:ImportLegacyJson");
        if(provider=="Postgres"&&import&&(!ulong.TryParse(config["Storage:LegacyGuildId"],out var legacyGuild)||legacyGuild!=_primary))throw new InvalidOperationException("Set Storage__LegacyGuildId to the verified source server ID before importing.");
        var path=Path.GetFullPath(config["Storage:Path"]??"App_Data/autothreads.json",environment.ContentRootPath);
        _initialize=()=>{
        var built=new Dictionary<ulong,GuildRuntime>();
        foreach(var id in ids){
            var channelPath=id==_primary?path:path+"."+id.ToString(CultureInfo.InvariantCulture);
            var store=new CommunityStore(channelPath+".community.json",provider=="Postgres"?new PostgresCommunityPersistence(connection!,id,separateLibrary:true):null,import&&id==_primary,channelPath);
            var library=new LibraryRepository(store,provider=="Postgres"?new PostgresLibraryRepository(connection!,id):null);
            var channels=new ChannelStore(channelPath,provider=="Postgres"?store:null);
            built.Add(id,new GuildRuntime(new BotSettings(primary.Token,id),store,library,channels,client,catalog,contests,graphics,factory,logs,dispatcher.PersonalOperations,ledger));
        }
        return built;};
    }
    public async Task InitializeAsync(ILogger logger,CancellationToken ct)
    {
        await _initialization.WaitAsync(ct);
        try{
            if(Initialized)return;
            var built=await StartupRetry.RunAsync(async token=>{var result=_initialize();foreach(var g in result.Values)await g.Erasure.ReplayAsync(token);return result;},logger,"storage",ct);
            Volatile.Write(ref _guilds,built);
        }finally{_initialization.Release();}
    }
    public async Task<bool> ReadyAsync(DiscordSocketClient client,CancellationToken ct=default){if(!Initialized||client.ConnectionState!=Discord.ConnectionState.Connected||All.Any(g=>client.GetGuild(g.Settings.GuildId) is null||!g.State.CommandsRegistered))return false;return (await Task.WhenAll(All.Select(g=>g.Store.ProbeAsync(ct)))).All(x=>x);}
}
