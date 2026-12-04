using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;
using OazaBot.Features.AutoThreads;

var builder = WebApplication.CreateBuilder(args);
var token = builder.Configuration["Discord:Token"];
if (string.IsNullOrWhiteSpace(token))
    throw new InvalidOperationException("Set Discord__Token or Discord:Token in user secrets.");
if (!ulong.TryParse(builder.Configuration["Discord:GuildId"], out var guildId) || guildId == 0)
    throw new InvalidOperationException("Set Discord__GuildId to the Discord server ID.");
builder.Services.AddSingleton(new BotSettings(token, guildId));
builder.Services.AddSingleton(new DiscordSocketClient(new DiscordSocketConfig
{
    GatewayIntents = GatewayIntents.Guilds | GatewayIntents.GuildMessages,
    MessageCacheSize = 0
}));
var path = builder.Configuration["Storage:Path"] ?? "App_Data/autothreads.json";
var channelPath=Path.GetFullPath(path,builder.Environment.ContentRootPath);
var provider=builder.Configuration["Storage:Provider"]??"Json";
if(provider is not ("Json" or "Postgres"))throw new InvalidOperationException("Unknown Storage:Provider.");
var connection=builder.Configuration.GetConnectionString("OazaBot");
if(provider=="Postgres"&&string.IsNullOrWhiteSpace(connection))throw new InvalidOperationException("Set ConnectionStrings__OazaBot.");
var importLegacy=builder.Configuration.GetValue<bool>("Storage:ImportLegacyJson");
if(provider=="Postgres"&&importLegacy&&(!ulong.TryParse(builder.Configuration["Storage:LegacyGuildId"],out var legacyGuild)||legacyGuild!=guildId))throw new InvalidOperationException("Set Storage__LegacyGuildId to the verified source server ID before importing.");
var storage=new CommunityStore(channelPath+".community.json",
    provider=="Postgres"?new PostgresCommunityPersistence(connection!,guildId,separateLibrary:true):null,
    importLegacy,channelPath);
builder.Services.AddSingleton(storage);
builder.Services.AddSingleton(new LibraryRepository(storage,provider=="Postgres"?new PostgresLibraryRepository(connection!,guildId):null));
builder.Services.AddSingleton(new ChannelStore(channelPath,provider=="Postgres"?storage:null));
builder.Services.AddSingleton<CommunityFeature>();
builder.Services.AddSingleton<PanelFeature>();
builder.Services.AddHttpClient("book-catalog", c=>{c.Timeout=TimeSpan.FromSeconds(15);c.MaxResponseContentBufferSize=4*1024*1024;c.DefaultRequestHeaders.UserAgent.ParseAdd("OazaBot/0.3");})
    .ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false});
builder.Services.AddSingleton<IBookMetadataProvider,GoogleBooksProvider>();
builder.Services.AddSingleton<IBookMetadataProvider,OpenLibraryProvider>();
builder.Services.AddSingleton<BookCatalog>();
builder.Services.AddSingleton<CatalogFeature>();
builder.Services.AddSingleton<AutoThreadFeature>();
builder.Services.AddSingleton<BotState>();
builder.Services.AddSingleton<InteractionDispatcher>();
builder.Services.AddHostedService<DiscordBotService>();
builder.Services.AddHostedService<StorageBackupService>();
var app = builder.Build();
app.MapGet("/", () => Results.Text("OazaBot"));
app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));
app.MapGet("/health/ready", (DiscordSocketClient client, BotState state, CommunityStore communityStorage) =>
    client.ConnectionState == ConnectionState.Connected && state.CommandsRegistered && communityStorage.Probe()
        ? Results.Ok(new { status = "ready" })
        : Results.Json(new { status = "not-ready" }, statusCode: 503));
// Detailed counters are disabled unless an operator configures a secret.
app.MapGet("/health/metrics",(HttpContext context,InteractionDispatcher dispatcher,IConfiguration config)=>{
    var secret=config["Monitoring:Key"];
    var supplied=context.Request.Headers["X-Monitoring-Key"].ToString();
    if(string.IsNullOrEmpty(secret)||!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(secret),System.Text.Encoding.UTF8.GetBytes(supplied)))return Results.NotFound();
    using var process=System.Diagnostics.Process.GetCurrentProcess();
    return Results.Ok(new{interactions=dispatcher.Snapshot(),deferredAck=InteractionTelemetry.Snapshot(),memoryBytes=process.WorkingSet64,managedBytes=GC.GetTotalMemory(false),cpuSeconds=process.TotalProcessorTime.TotalSeconds,threads=process.Threads.Count});
});
app.Run();