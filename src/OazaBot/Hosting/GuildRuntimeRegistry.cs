using Discord.WebSocket;
using OazaBot.Features.AutoThreads;
using System.Globalization;
using System.Threading.Channels;
using OazaBot.Infrastructure;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.Infrastructure.Persistence;
using OazaBot.Features.Library.Interactions;
namespace OazaBot.Hosting;

// Explicit operator approval, not public self-service. Every guild has separate features and storage.
public sealed class GuildRuntime
{
    public BotSettings Settings
    {
        get;
    }
    public CommunityStore Store
    {
        get;
    }
    public LibraryRepository Library
    {
        get;
    }
    public ChannelStore Channels
    {
        get;
    }
    public CommunityFeature Community
    {
        get;
    }
    public CatalogFeature Catalog
    {
        get;
    }
    public PanelFeature Panels
    {
        get;
    }
    public SocialFeature Social
    {
        get;
    }
    public AccessPanel Access
    {
        get;
    }
    public PrivacyFeature Privacy
    {
        get;
    }
    public PersonalErasureService Erasure
    {
        get;
    }
    public AutoThreadFeature AutoThreads
    {
        get;
    }
    public BotState State { get; } = new();
    public GuildExecutionGate Lifecycle
    {
        get;
    }
    public Channel<Func<Task>> ThreadQueue { get; } = Channel.CreateBounded<Func<Task>>(new BoundedChannelOptions(512) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });
    public GuildRuntime(BotSettings settings, CommunityStore store, LibraryRepository library, ChannelStore channels, DiscordSocketClient client, BookCatalog catalog, ContestCatalog contests, BingoGraphic graphics, IHttpClientFactory factory, ILoggerFactory logs, PersonalOperationGate operations, ErasureLedger ledger, bool enabled = true)
    {
        Lifecycle = new(enabled);
        Settings = settings;
        Store = store;
        Library = library;
        Channels = channels;
        Access = new(settings, store, logs.CreateLogger<AccessPanel>());
        Community = new(client, settings, store, library, channels, logs.CreateLogger<CommunityFeature>(), operations, ledger);
        Catalog = new(settings, catalog, store, library, factory, logs.CreateLogger<CatalogFeature>());
        Panels = new(settings, Community, store, library, channels, Catalog, logs.CreateLogger<PanelFeature>());
        Social = new(settings, store, library, contests, graphics, logs.CreateLogger<SocialFeature>());
        Erasure = new(settings.GuildId, store, operations, ledger, owner => { Catalog.InvalidateOwner(owner); Panels.InvalidateOwner(owner); Social.InvalidateTotals(); });
        Privacy = new(settings, store, library, logs.CreateLogger<PrivacyFeature>(), Erasure, () => Lifecycle.Accepting);
        AutoThreads = new(channels, store, settings, logs.CreateLogger<AutoThreadFeature>());
    }
}
public sealed class GuildRuntimeRegistry
{
    private Dictionary<ulong, GuildRuntime> _guilds = new();
    private readonly ulong _primary;
    private readonly ulong[] _seed;
    private readonly string? _legacyAdditional;
    private readonly GuildEnrollmentStore? _enrollments;
    private readonly DiscordSocketClient _client;
    private readonly Func<GuildEnrollment, GuildRuntime> _build;
    private volatile bool _initialized;
    private readonly SemaphoreSlim _initialization = new(1, 1);
    public bool Initialized => _initialized;
    public bool DynamicEnabled => _enrollments is not null;
    public ulong PrimaryId => _primary;
    public int ConfiguredCount => Initialized ? All.Count(g => g.Lifecycle.Desired) : _seed.Length;
    // Retained scopes include paused and departed guilds so privacy and backups still work.
    public IReadOnlyCollection<GuildRuntime> All => Volatile.Read(ref _guilds).Values;
    public GuildRuntime? FindRetained(ulong? id) => id is { } guild ? Volatile.Read(ref _guilds).GetValueOrDefault(guild) : null;
    public GuildRuntime? Find(ulong? id) => FindRetained(id) is { } g && g.Lifecycle.Accepting ? g : null;
    public static ulong[] ParseGuilds(ulong primary, string? additional)
    {
        var ids = new HashSet<ulong> { primary };
        foreach (var value in (additional ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) || id == 0)
                throw new InvalidOperationException("Invalid Discord:AdditionalGuildIds.");
            ids.Add(id);
        }
        if (primary == 0 || ids.Count > 10)
            throw new InvalidOperationException("Configure between one and ten allowed guilds.");
        return ids.Order().ToArray();
    }
    public static ulong? DmGuild(string customId, ulong primary)
    {
        var p = customId.Split(':');
        if (p[0] is not ("remdm" or "clubdm"))
            return null;
        if (p.Length == 3)
            return primary; // pre-0.5 components were created only for the primary guild.
        return p.Length == 4 && ulong.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id != 0 ? id : null;
    }
    public GuildRuntime? FindDm(string customId) => Find(DmGuild(customId, _primary));
    public GuildRuntimeRegistry(BotSettings primary, IConfiguration config, IHostEnvironment environment, DiscordSocketClient client, BookCatalog catalog, ContestCatalog contests, BingoGraphic graphics, IHttpClientFactory factory, ILoggerFactory logs, InteractionDispatcher dispatcher, ErasureLedger ledger)
    {
        _primary = primary.GuildId;
        _client = client;
        _legacyAdditional = config["Discord:AdditionalGuildIds"];
        var provider = config["Storage:Provider"] ?? "Json";
        var ids = provider == "Postgres" ? new[] { _primary } : ParseGuilds(_primary, _legacyAdditional);
        _seed = ids;
        if (provider is not ("Json" or "Postgres"))
            throw new InvalidOperationException("Unknown Storage:Provider.");
        if (ids.Length > 1 && provider != "Postgres")
            throw new InvalidOperationException("Multi-guild requires PostgreSQL.");
        var connection = config.GetConnectionString("OazaBot");
        if (provider == "Postgres" && string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("Set ConnectionStrings__OazaBot.");
        _enrollments = provider == "Postgres" ? new GuildEnrollmentStore(connection!, _primary) : null;
        var import = config.GetValue<bool>("Storage:ImportLegacyJson");
        if (provider == "Postgres" && import && (!ulong.TryParse(config["Storage:LegacyGuildId"], out var legacyGuild) || legacyGuild != _primary))
            throw new InvalidOperationException("Set Storage__LegacyGuildId to the verified source server ID before importing.");
        var path = Path.GetFullPath(config["Storage:Path"] ?? "App_Data/autothreads.json", environment.ContentRootPath);
        _build = row =>
        {
            var id = row.Id;
            var channelPath = id == _primary ? path : path + "." + id.ToString(CultureInfo.InvariantCulture);
            var store = new CommunityStore(channelPath + ".community.json", provider == "Postgres" ? new PostgresCommunityPersistence(connection!, id, separateLibrary: true) : null, import && id == _primary, channelPath);
            var library = new LibraryRepository(store, provider == "Postgres" ? new PostgresLibraryRepository(connection!, id) : null);
            var channels = new ChannelStore(channelPath, provider == "Postgres" ? store : null);
            return new GuildRuntime(new BotSettings(primary.Token, id), store, library, channels, client, catalog, contests, graphics, factory, logs, dispatcher.PersonalOperations, ledger, row.Enabled);
        };
    }
    public async Task InitializeAsync(ILogger logger, CancellationToken ct)
    {
        await _initialization.WaitAsync(ct);
        try
        {
            if (Initialized)
                return;
            var built = await StartupRetry.RunAsync(async token =>
            {
                var rows = _enrollments is null ? _seed.Select(id => new GuildEnrollment(id, true)).ToArray() : await _enrollments.InitializeAsync(() => ParseGuilds(_primary, _legacyAdditional), token);
                var result = new Dictionary<ulong, GuildRuntime>();
                foreach (var row in rows)
                {
                    var g = _build(row);
                    await g.Erasure.ReplayAsync(token);
                    result.Add(row.Id, g);
                }
                return result;
            }, logger, "storage", ct);
            Volatile.Write(ref _guilds, built);
            _initialized = true;
        }
        finally { _initialization.Release(); }
    }
    public async Task SetEnabledAsync(ulong id, bool enabled, CancellationToken ct = default)
    {
        if (!Initialized || _enrollments is null)
            throw new ArgumentException("Zarządzanie serwerami wymaga gotowego PostgreSQL.");
        await _initialization.WaitAsync(ct);
        try
        {
            var rows = All.Select(g => new GuildEnrollment(g.Settings.GuildId, g.Lifecycle.Desired)).ToArray();
            bool Joined() => _client.ConnectionState == Discord.ConnectionState.Connected && _client.GetGuild(id) is not null;
            GuildEnrollmentRules.RequireChange(_primary, rows, id, enabled, Joined());
            var g = FindRetained(id);
            if (g?.Lifecycle.Desired == enabled)
                return;
            // Prepare a new scope and replay its ledger before publishing it to any handler.
            if (g is null)
            {
                g = _build(new(id, false));
                await g.Erasure.ReplayAsync(ct);
            }
            if (enabled && !Joined())
                throw new ArgumentException("Serwer nie jest już dostępny na Discordzie.");
            await _enrollments.SetAsync(id, enabled, Joined(), ct);
            if (!enabled)
                g.Lifecycle.SetDesired(false);
            if (FindRetained(id) is null)
            {
                var next = new Dictionary<ulong, GuildRuntime>(Volatile.Read(ref _guilds)) { { id, g } };
                Volatile.Write(ref _guilds, next);
            }
            g.State.CommandsRegistered = false;
            if (enabled)
                g.Lifecycle.SetDesired(true);
        }
        finally { _initialization.Release(); }
    }
    public async Task LeaveAsync(ulong id, CancellationToken ct = default)
    {
        if (!Initialized || _enrollments is null || id == _primary)
            throw new ArgumentException("Nie można opuścić głównego serwera ani zarządzać nim bez PostgreSQL.");
        await _initialization.WaitAsync(ct);
        try
        {
            var g = FindRetained(id);
            // Pending unapproved invitations have no workers or stored personal data.
            if (g is not null && (g.Lifecycle.Desired || !g.Lifecycle.Stopped))
                throw new ArgumentException("Najpierw dezaktywuj serwer i zaczekaj na zakończenie trwających operacji.");
            if (_client.ConnectionState != Discord.ConnectionState.Connected || _client.GetGuild(id) is not { } guild)
                throw new ArgumentException("Serwer nie jest dostępny na Discordzie.");
            await guild.LeaveAsync();
            if (g is not null)
                g.State.CommandsRegistered = false;
        }
        finally { _initialization.Release(); }
    }
    public async Task<bool> ReadyAsync(DiscordSocketClient client, CancellationToken ct = default)
    {
        if (!Initialized || client.ConnectionState != Discord.ConnectionState.Connected)
            return false;
        var active = All.Where(g => g.Lifecycle.Desired).ToArray();
        if (active.Any(g => client.GetGuild(g.Settings.GuildId) is null || !g.Lifecycle.Accepting || !g.State.CommandsRegistered))
            return false;
        return (await Task.WhenAll(active.Select(g => g.Store.ProbeAsync(ct)))).All(x => x);
    }
}
