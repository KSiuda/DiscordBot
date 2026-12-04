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
builder.Services.AddSingleton(new ChannelStore(Path.GetFullPath(path, builder.Environment.ContentRootPath)));
builder.Services.AddSingleton(new CommunityStore(Path.GetFullPath(path, builder.Environment.ContentRootPath) + ".community.json"));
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
builder.Services.AddHostedService<DiscordBotService>();
var app = builder.Build();
app.MapGet("/", () => Results.Text("OazaBot"));
app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));
app.MapGet("/health/ready", (DiscordSocketClient client, BotState state) =>
    client.ConnectionState == ConnectionState.Connected && state.CommandsRegistered
        ? Results.Ok(new { status = "ready" })
        : Results.Json(new { status = "not-ready" }, statusCode: 503));
app.Run();