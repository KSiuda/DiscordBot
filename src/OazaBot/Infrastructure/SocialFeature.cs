using Discord;
using Discord.WebSocket;
using System.Globalization;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.DiscordTransport.Components;
namespace OazaBot.Infrastructure;

public sealed partial class SocialFeature(BotSettings settings, CommunityStore store, LibraryRepository library, ContestCatalog contests, BingoGraphic graphics, ILogger<SocialFeature> logger)
{
    private static DateOnly Today => SocialRules.Today;
    private static string Clip(string s, int n) => BookIdentity.Clip(s.Replace('\r', ' ').Replace('\n', ' '), n);
    private static string Id(SocketGuildUser u, string key) => $"social:{u.Id}:{key}";
    private static bool Admin(SocketGuildUser u) => u.GuildPermissions.ManageGuild;
    private static int Num(string s) => int.TryParse(s, out var n) ? n : throw new ArgumentException("Nieprawidłowy wybór.");
    private static ulong UserId(string s) => ulong.TryParse(s, out var n) && n != 0 ? n : throw new ArgumentException("Nieprawidłowy wybór.");
    private static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    private static string Safe(string s) => s.Replace("\\", "\\\\").Replace("*", "\\*").Replace("_", "\\_").Replace((char)96, ' ').Replace("<", "‹").Replace(">", "›").Replace("[", "\\[").Replace("]", "\\]");
    private static string On(bool v) => v ? "włączone" : "wyłączone";
    private SocketGuildUser Authorize(SocketInteraction i)
    {
        if (i.GuildId != settings.GuildId || i.User is not SocketGuildUser u)
            throw new ArgumentException("Brak dostępu.");
        return u;
    }
    private static void RequireAdmin(SocketGuildUser u)
    {
        if (!Admin(u))
            throw new ArgumentException("Brak uprawnień.");
    }
    public static IEnumerable<SlashCommandBuilder> Commands() => new[] { "spolecznosc", "profil", "buddyread", "bingo", "wyzwania", "konkursy", "statystyki-oazy", "losuj-ksiazke" }.Select(n => new SlashCommandBuilder().WithName(n).WithDescription("Otwórz prywatny panel społeczności czytelniczej"));
    public static bool IsCommand(string n) => n is "spolecznosc" or "profil" or "buddyread" or "bingo" or "wyzwania" or "konkursy" or "statystyki-oazy" or "losuj-ksiazke";
    private static string Route(string n) => n switch { "profil" => "profile", "buddyread" => "buddy", "bingo" => "bingo", "wyzwania" => "challenge", "konkursy" => "contest", "statystyki-oazy" => "stats", "losuj-ksiazke" => "tbr", _ => "home" };
    private static ComponentBuilder Back(SocketGuildUser u, string parent = "home") => PanelRows.Create().WithButton("Wstecz", Id(u, parent), ButtonStyle.Secondary, row: 4).WithButton("Menu główne", $"panel:{u.Id}:nav:home", ButtonStyle.Secondary, row: 4).WithButton("Zamknij", Id(u, "close"), ButtonStyle.Secondary, row: 4);
    private static Embed Card(string title, string body) => new EmbedBuilder().WithTitle(Clip(title, 250)).WithDescription(BookIdentity.Clip(body, 4000)).WithColor(new Color(0xD6A34A)).WithFooter("Oaza Czytelników • panel prywatny").Build();
    private static async Task Show(SocketInteraction i, string title, string body, ComponentBuilder b)
    {
        var e = Card(title, body);
        var c = PanelRows.Build(b);
        if (i.HasResponded)
            await i.ModifyOriginalResponseAsync(m => { m.Content = ""; m.Embed = e; m.Components = c; m.AllowedMentions = AllowedMentions.None; });
        else if (i is SocketMessageComponent component)
            await component.UpdateAsync(m => { m.Content = ""; m.Embed = e; m.Components = c; m.AllowedMentions = AllowedMentions.None; });
        else
            await i.RespondAsync(embed: e, components: c, ephemeral: true, allowedMentions: AllowedMentions.None);
    }
    private static Task Ack(SocketInteraction i) => i.HasResponded ? Task.CompletedTask : InteractionTelemetry.ObserveAsync(i, i.DeferAsync(ephemeral: i is SocketSlashCommand || i is SocketModal modal && modal.Message is null));
    private static void Select(ComponentBuilder b, SocketGuildUser u, string key, string placeholder, IEnumerable<(string Label, string Value, string? Desc)> options, int row = 0)
    {
        var choices = options.Take(25).ToArray();
        if (choices.Length == 0)
            return;
        var m = new SelectMenuBuilder().WithCustomId(Id(u, key)).WithPlaceholder(placeholder);
        foreach (var x in choices)
            m.AddOption(Clip(x.Label, 100), x.Value, x.Desc is null ? null : Clip(x.Desc, 100));
        b.WithSelectMenu(m, row: row);
    }
    private static int Page(ComponentBuilder b, SocketGuildUser u, string key, int page, int total, int size = 20)
    {
        page = Math.Clamp(page, 0, Math.Max(0, (total - 1) / size));
        b.WithButton("◀", Id(u, key + "." + (page - 1)), ButtonStyle.Secondary, disabled: page == 0, row: 3).WithButton("▶", Id(u, key + "." + (page + 1)), ButtonStyle.Secondary, disabled: (page + 1) * size >= total, row: 3);
        return page;
    }
    private static ModalBuilder Modal(SocketGuildUser u, string key, string title) => new ModalBuilder().WithCustomId(Id(u, key)).WithTitle(title);
    private static void Choice(ModalBuilder m, string label, string key, IEnumerable<(string, string)> values) => m.AddSelectMenu(label, key, values.Select(x => new SelectMenuOptionBuilder().WithLabel(x.Item1).WithValue(x.Item2)).ToList(), placeholder: "Wybierz");
    public async Task OpenAsync(SocketSlashCommand c)
    {
        try
        {
            var u = Authorize(c);
            await Ack(c);
            await Render(c, u, Route(c.Data.Name));
        }
        catch (Exception e) { await Error(c, e); }
    }
    private void Require(SocketGuildUser u, string[] key)
    {
        var policy = store.ReadAccess();
        var f = FeatureAccessService.SocialAction(key);
        if (f is { } feature)
            FeatureAccessService.Require(policy, feature, (IGuildUser)u);
        if (ReleaseAccessRules.RequiresLibrary(key))
            FeatureAccessService.Require(policy, Feature.Library, (IGuildUser)u);
        if (key[0] is "home" or "tools" or "activities" or "writers" or "events" or "places")
        {
            var s = store.ReadIntegrations();
            var roles = ((IGuildUser)u).RoleIds;
            var admin = Admin(u);
            bool visible(IntegrationSlot slot, ulong id) => FeatureDependencies.Visible(u, slot, id);
            var allowed = key[0] switch
            {
                "activities" => FeatureDependencies.Activities(policy, roles, admin),
                "writers" => Can(u, policy, Feature.LiteraryContests),
                "events" => FeatureDependencies.Events(policy, s, u),
                "places" => FeatureDependencies.Places(policy, s, roles, admin, visible),
                _ => FeatureDependencies.Social(policy, s, u)
            };
            if (!allowed)
                throw new ArgumentException("Brak dostępnych funkcji w tej sekcji. Prywatność: /prywatnosc.");
        }
    }
    private async Task Render(SocketInteraction i, SocketGuildUser u, string key)
    {
        Require(u, [key]);
        switch (key)
        {
            case "home":
                await DiscoveryHome(i, u);
                break;
            case "tools":
                await LegacySocialHome(i, u);
                break;
            case "activities":
                await ActivityTools(i, u, false);
                break;
            case "writers":
                await ActivityTools(i, u, true);
                break;
            case "places":
                await DiscoveryPlaces(i, u);
                break;
            case "profile":
                await Profile(i, u);
                break;
            case "buddy":
                await Buddies(i, u, 0);
                break;
            case "bingo":
                await Boards(i, u, 0);
                break;
            case "challenge":
                await Challenges(i, u, 0);
                break;
            case "contest":
                await Contests(i, u, "all", 0);
                break;
            case "stats":
                await StatsMenu(i, u);
                break;
            case "tbr":
                await Tbr(i, u, 0);
                break;
            default:
                throw new ArgumentException("Nieznany panel.");
        }
    }
    private async Task LegacySocialHome(SocketInteraction i, SocketGuildUser u)
    {
        var policy = store.ReadAccess();
        var roles = ((IGuildUser)u).RoleIds;
        var buttons = PanelRows.Create().WithButton("Menu główne", $"panel:{u.Id}:nav:home", ButtonStyle.Secondary, row: 4).WithButton("Zamknij", Id(u, "close"), ButtonStyle.Secondary, row: 4);
        var modern = store.ReadIntegrations().Club.CommunityDiscoveryHome;
        var items = modern ? new (Feature Feature, string Route)[] { (Feature.ReaderProfile, "profile"), (Feature.CommunityStatistics, "stats") } :
            new (Feature Feature, string Route)[] { (Feature.ReaderProfile, "profile"), (Feature.BuddyRead, "buddy"), (Feature.Bingo, "bingo"), (Feature.Challenges, "challenge"), (Feature.LiteraryContests, "contest"), (Feature.CommunityStatistics, "stats"), (Feature.RandomTbr, "tbr") };
        var lines = new List<string>();
        int visibleIndex = 0;
        foreach (var item in items)
        {
            var access = FeatureAccessService.Evaluate(policy, item.Feature, (IGuildUser)u);
            if (!FeatureAccessService.ShowButton(access, Admin(u)))
                continue;
            buttons.WithButton((access.Allowed ? "" : "🔒 ") + FeatureAccessService.Label(item.Feature), Id(u, item.Route), disabled: !access.Allowed, row: visibleIndex++ / 3);
            if (!access.Allowed)
                lines.Add("🔒 " + FeatureAccessService.Label(item.Feature) + ": " + access.Message);
        }
        if (modern)
        {
            if (FeatureDependencies.Activities(policy, roles, Admin(u)))
                buttons.WithButton("Aktywności czytelnicze", Id(u, "activities"), row: 1);
            if (Can(u, policy, Feature.LiteraryContests))
                buttons.WithButton("Dla piszących", Id(u, "writers"), row: 1);
            if (FeatureAccessService.Evaluate(policy, Feature.Library, (IGuildUser)u).Allowed)
                buttons.WithButton("Biblioteczka", $"panel:{u.Id}:nav:books", row: 2);
            else if (Admin(u))
                buttons.WithButton("🔒 Biblioteczka", $"panel:{u.Id}:nav:books", disabled: true, row: 2);
        }
        var state = store.ReadIntegrations();
        if (FeatureDependencies.Events(policy, state, u))
            buttons.WithButton("Wydarzenia czytelnicze", Id(u, "events"), row: 3);
        if (FeatureDependencies.NextRead(policy, state, roles, Admin(u), (slot, id) => FeatureDependencies.Visible(u, slot, id)))
            buttons.WithButton("Pick My Next Read", Id(u, "nextlist.0"), row: 2);
        if (FeatureDependencies.Places(policy, state, roles, Admin(u), (slot, id) => FeatureDependencies.Visible(u, slot, id)))
            buttons.WithButton("Miejsca na Oazie", Id(u, "places"), row: 3);
        if (store.ReadIntegrations().Club.CommunityDiscoveryHome)
            buttons.WithButton("Wróć do odkrywania", Id(u, "home"), row: 3);
        buttons.WithButton("Prywatność i usuwanie danych", $"privacy:{u.Id}:home", ButtonStyle.Secondary, row: 3);
        await Show(i, store.ReadIntegrations().Club.CommunityDiscoveryHome ? "📚 Narzędzia czytelnicze" : "🌴 Społeczność Oazy", "Wybierz funkcję. Udostępnianie danych wymaga osobnej zgody.\n" + string.Join("\n", lines), buttons);
    }
    private async Task ActivityTools(SocketInteraction i, SocketGuildUser u, bool writers)
    {
        var policy = store.ReadAccess();
        var b = Back(u, "tools");
        var lines = new List<string>();
        var items = writers ? new (Feature Feature, string Route)[] { (Feature.LiteraryContests, "contest") } :
            new (Feature Feature, string Route)[] { (Feature.BuddyRead, "buddy"), (Feature.Bingo, "bingo"), (Feature.Challenges, "challenge") };
        foreach (var item in items)
        {
            var access = FeatureAccessService.Evaluate(policy, item.Feature, (IGuildUser)u);
            if (!FeatureAccessService.ShowButton(access, Admin(u)))
                continue;
            b.WithButton((access.Allowed ? "" : "🔒 ") + FeatureAccessService.Label(item.Feature), Id(u, item.Route), disabled: !access.Allowed, row: 0);
            if (!access.Allowed)
                lines.Add(FeatureAccessService.Label(item.Feature) + ": " + access.Message);
        }
        if (lines.Count == 0 && !items.Any(x => FeatureAccessService.Evaluate(policy, x.Feature, (IGuildUser)u).Allowed))
            lines.Add("Brak dostępnych narzędzi.");
        await Show(i, writers ? "✍️ Dla piszących" : "📚 Aktywności czytelnicze", (writers ? "Konkursy i terminy zgłoszeń." : "Wspólne lektury, plansze i wyzwania.") + "\n" + string.Join("\n", lines), b);
    }
    private Task Profile(SocketInteraction i, SocketGuildUser u) => ReaderCardHome(i, u);
    private async Task ProfileSettings(SocketInteraction i, SocketGuildUser u)
    {
        var policy = store.ReadAccess();
        var roles = ((IGuildUser)u).RoleIds;
        var canProfile = FeatureAccessService.Evaluate(policy, Feature.ReaderProfile, (IGuildUser)u).Allowed;
        var canStats = FeatureAccessService.Evaluate(policy, Feature.CommunityStatistics, (IGuildUser)u).Allowed;
        var p = store.ReadProfile(u.Id);
        var integration = store.ReadIntegrations();
        var buttons = PanelRows.Create();
        if (integration.Club.ReaderCards && canProfile)
            buttons.WithButton("Wstecz", Id(u, "profile"), ButtonStyle.Secondary, row: 4);
        else
            buttons.WithButton("Wstecz", $"privacy:{u.Id}:home", ButtonStyle.Secondary, row: 4);
        if (FeatureDependencies.Home(policy, integration, u))
            buttons.WithButton("Menu główne", $"panel:{u.Id}:nav:home", ButtonStyle.Secondary, row: 4);
        buttons.WithButton("Zamknij", Id(u, "close"), ButtonStyle.Secondary, row: 4);
        void PermissionButton(string label, string key, bool allowed, int row)
        {
            if (allowed || Admin(u))
                buttons.WithButton((allowed ? "" : "🔒 ") + label, Id(u, key), disabled: !allowed, row: row);
        }
        PermissionButton(p.ShareProfile ? "Ukryj profil" : "Udostępnij profil", "privacy.profile." + (p.ShareProfile ? "0" : "1"), p.ShareProfile || canProfile, 0);
        PermissionButton(p.ShareLibrary ? "Ukryj półki" : "Udostępnij półki", "privacy.library." + (p.ShareLibrary ? "0" : "1"), p.ShareLibrary || p.ShareProfile && canProfile && Can(u, policy, Feature.Library), 0);
        PermissionButton(p.ShareStats ? "Wyłącz statystyki" : "Dołącz do statystyk", "privacy.stats." + (p.ShareStats ? "0" : "1"), p.ShareStats || canStats, 1);
        PermissionButton("Edytuj opis", "bio", canProfile, 1);
        PermissionButton("Zobacz profil czytelnika", "reader", canProfile, 1);
        if (store.ReadIntegrations().Club.ReaderDirectory && canProfile)
            buttons.WithButton("Katalog czytelników", Id(u, "directory.0"), row: 2);
        if (store.ReadIntegrations().Club.ReaderCards && canProfile)
            buttons.WithButton("Moja wizytówka", Id(u, "profile"), row: 2);
        if (p.ListInDirectory)
            buttons.WithButton("Opuść katalog", Id(u, "directoryconsent.0"), row: 2);
        if (p.ShareReadingTrends)
            buttons.WithButton("Wycofaj zgodę na trendy", Id(u, "trendconsent.0"), row: 3);
        if (p.ShareCommonReadings)
            buttons.WithButton("Wycofaj zgodę na wspólne lektury", Id(u, "commonconsent.0"), row: 3);
        else if (store.ReadIntegrations().Club.CommonReadingDiscovery && canProfile && Can(u, policy, Feature.Library))
            buttons.WithButton("Wspólne lektury", Id(u, "common.0"), row: 3);
        buttons.WithButton("Prywatność i moje dane", $"privacy:{u.Id}:home", ButtonStyle.Secondary, row: 2);
        await Show(i, "👤 Widoczność profilu", $"Przycisk Zobacz profil czytelnika pozwala obejrzeć udostępniony profil innej osoby.\n\nProfil dla członków serwera: **{On(p.ShareProfile)}**\nUdostępnianie tytułów, autorów i półek: **{On(p.ShareLibrary)}**\nUdział w zbiorczych statystykach: **{On(p.ShareStats)}**\nKatalog czytelników: **{On(p.ListInDirectory)}**\nWspólne lektury: **{On(p.ShareCommonReadings)}**\nTrendy czytelnicze: **{On(p.ShareReadingTrends)}**\n\nUdostępniony profil obejmuje opis oraz, jeśli włączono wizytówki, dobrowolnie wpisane zainteresowania i ulubione książki.\n\n{Safe(p.Bio)}\n\nNotatki, oceny i daty ukończenia nie są udostępniane. Zgody możesz wycofać w każdej chwili.", buttons);
    }
    private async Task Reader(SocketInteraction i, SocketGuildUser u, ulong owner, int page, bool directory = false)
    {
        if (directory && (!store.ReadIntegrations().Club.ReaderDirectory || !ReaderCardRules.Listed(store.ReadProfile(owner))))
            throw new ArgumentException("Czytelnik nie jest już dostępny w katalogu.");
        if (owner == u.Id)
        {
            await Profile(i, u);
            return;
        }
        var p = store.ReadProfile(owner);
        if (!p.ShareProfile)
        {
            await Show(i, "👤 Profil czytelnika", "Ten czytelnik nie udostępnia swojego profilu. Wybierz inną osobę.", Back(u, "profile").WithButton("Wybierz czytelnika", Id(u, "reader"), row: 0));
            return;
        }
        var target = await ((IGuild)u.Guild).GetUserAsync(owner, CacheMode.AllowDownload);
        if (target is null || target.IsBot)
        {
            await Show(i, "👤 Profil czytelnika", "Czytelnik nie jest dostępny na tym serwerze.", Back(u, "profile").WithButton("Wybierz czytelnika", Id(u, "reader"), row: 0));
            return;
        }
        var policy = store.ReadAccess();
        bool Allowed(FeaturePolicy access, Feature feature, IGuildUser member) => FeatureAccessService.Evaluate(access, feature, member).Allowed;
        if (!ReleaseAccessRules.CanViewProfile(p, Allowed(policy, Feature.ReaderProfile, u), Allowed(policy, Feature.ReaderProfile, target)))
            throw new ArgumentException("Profil niedostępny.");
        var books = ReleaseAccessRules.CanViewShelf(p, true, true, Allowed(policy, Feature.Library, u), Allowed(policy, Feature.Library, target)) ?
            await library.ReadAsync(owner, d => d.Books.Where(x => x.Owner == owner).OrderByDescending(x => x.Id).Select(x => SharedReading.From(x)).ToArray()) : [];
        var live = u.Guild.GetUser(owner) as IGuildUser;
        if (live is null)
            live = await ((IGuild)u.Guild).GetUserAsync(owner, CacheMode.AllowDownload);
        if (live is null || live.IsBot)
            throw new ArgumentException("Czytelnik niedostępny.");
        policy = store.ReadAccess();
        var current = store.ReadProfile(owner);
        if (!ReleaseAccessRules.CanViewProfile(current, Allowed(policy, Feature.ReaderProfile, u), Allowed(policy, Feature.ReaderProfile, live)))
            throw new ArgumentException("Profil niedostępny.");
        var showShelf = ReleaseAccessRules.CanViewShelf(current, true, true, Allowed(policy, Feature.Library, u), Allowed(policy, Feature.Library, live));
        if (directory && (!store.ReadIntegrations().Club.ReaderDirectory || !DirectoryAvailable(u, owner) || !ReaderCardRules.Listed(current)))
            throw new ArgumentException("Czytelnik nie jest już dostępny w katalogu.");
        if (!current.ShareProfile)
        {
            await Show(i, "👤 Profil czytelnika", "Ten czytelnik nie udostępnia już swojego profilu.", Back(u, "profile").WithButton("Wybierz czytelnika", Id(u, "reader"), row: 0));
            return;
        }
        if (!showShelf)
            books = [];
        var b = Back(u, "profile").WithButton("Wybierz czytelnika", Id(u, "reader"), row: 0);
        if (directory)
            b.WithButton("Katalog", Id(u, "directory.0"), row: 0);
        if (books.Length > 12)
            page = Page(b, u, (directory ? "directorypage." : "readerpage.") + owner, page, books.Length, 12);
        else
            page = 0;
        var body = (store.ReadIntegrations().Club.ReaderCards ? ReaderCardBody(current) : Safe(current.Bio)) + (showShelf ? $"\n\nUdostępnione książki: {books.Length}\n" + string.Join("\n", books.Skip(page * 12).Take(12).Select(x => $"• {Safe(Clip(x.Title, 100))} — {Safe(Clip(x.Author, 70))} ({x.Status})")) : "\n\nBiblioteczka prywatna.");
        await Show(i, "👤 " + target.Username, body, b);
    }
    private async Task StatsMenu(SocketInteraction i, SocketGuildUser u)
    {
        var p = store.ReadProfile(u.Id);
        var b = Back(u).WithButton("Ten miesiąc", Id(u, "stat.month"), row: 0).WithButton("Poprzedni miesiąc", Id(u, "stat.previous"), row: 0).WithButton("Ten rok", Id(u, "stat.year"), row: 1).WithButton("Poprzedni rok", Id(u, "stat.lastyear"), row: 1).WithButton("Ustawienia prywatności", Id(u, "privacysettings"), row: 2);
        if (store.ReadIntegrations().Club.ReadingTrends)
            b.WithButton("Trendy czytelnicze", Id(u, "trendsmenu"), row: 2);
        if (p.ShareReadingTrends)
            b.WithButton("Wycofaj zgodę na trendy", Id(u, "trendconsent.0"), row: 3);
        await Show(i, "📊 Statystyki Oazy", "Sumy pochodzą wyłącznie z biblioteczek osób, które dobrowolnie włączyły udział. Wyniki pokazujemy przy minimum 5 aktywnych czytelnikach. Bez rankingu osób. Wyniki mogą być opóźnione do 30 sekund.\nTwój udział: " + On(p.ShareStats), b);
    }
    private readonly SemaphoreSlim _aggregateGate = new(1, 1);
    private readonly Dictionary<string, (ReadingTotals Value, DateTimeOffset Until)> _aggregateCache = new();
    private long _aggregateGeneration;
    public void InvalidateTotals() => Interlocked.Increment(ref _aggregateGeneration);
    private async Task<ReadingTotals> SharedTotals(HashSet<ulong> owners, DateOnly start, DateOnly end)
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
    private HashSet<ulong> VisibleStatsOwners(SocketGuildUser u) => store.ReadSocial(d => ReleaseAccessRules.StatisticsOwners(d.Social, id => u.Guild.GetUser(id) is { } member && !member.IsBot && Can(member, d.Access, Feature.CommunityStatistics) && Can(member, d.Access, Feature.Library)));
    private async Task Stats(SocketInteraction i, SocketGuildUser u, string period)
    {
        var today = Today;
        var month = new DateOnly(today.Year, today.Month, 1);
        var (start, end) = period switch
        {
            "month" => (month, today),
            "previous" => (month.AddMonths(-1), month.AddDays(-1)),
            "year" => (new DateOnly(today.Year, 1, 1), today),
            "lastyear" => (new DateOnly(today.Year - 1, 1, 1), new DateOnly(today.Year - 1, 12, 31)),
            _ => throw new ArgumentException("Nieznany okres.")
        };
        var owners = VisibleStatsOwners(u);
        var totals = owners.Count >= 5 ? await SharedTotals(owners, start, end) : new ReadingTotals(0, 0, 0);
        if (!VisibleStatsOwners(u).SetEquals(owners) || !Can(u, store.ReadAccess(), Feature.CommunityStatistics))
            throw new ArgumentException("Zgody się zmieniły. Odśwież panel.");
        await Show(i, "📊 Oaza • " + Day(start) + " – " + Day(end), totals.Readers < 5 ? "Za mało aktywnych uczestników, aby pokazać wyniki." : $"Uczestnicy z ukończonymi książkami: **{totals.Readers}**\nKsiążki: **{totals.Books}**\nStrony: **{totals.Pages}**", Back(u, "stats"));
    }
    private async Task Tbr(SocketInteraction i, SocketGuildUser u, int exclude)
    {
        FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
        var books = await library.ReadAsync(u.Id, d => d.Books.Where(b => b.Status == "planowana").ToArray());
        if (books.Length == 0)
        {
            await Show(i, "🎲 Losowanie z TBR", "Twoja półka planowanych książek jest pusta.", Back(u));
            return;
        }
        var candidates = books.Length > 1 ? books.Where(b => b.Id != exclude).ToArray() : books;
        var book = candidates[Random.Shared.Next(candidates.Length)];
        await Show(i, "🎲 " + book.Title, $"{Safe(book.Author)}\n{(book.Pages > 0 ? $"{book.Pages} stron" : "Nieznana liczba stron")}\nWylosowano z {books.Length} planowanych książek.", Back(u).WithButton("Losuj ponownie", Id(u, "reroll." + book.Id), row: 0).WithButton("Zaczynam czytać", Id(u, "startbook." + book.Id), ButtonStyle.Success, row: 0));
    }
    private async Task Contests(SocketInteraction i, SocketGuildUser u, string filter, int page)
    {
        var feed = await contests.GetAsync();
        var items = feed.Entries.Where(x => x.Deadline >= Today && (x.Start is null || x.Start <= Today) && (filter == "all" || x.Category.Contains(filter, StringComparison.OrdinalIgnoreCase))).ToArray();
        var b = Back(u);
        page = Page(b, u, "contestpage." + filter, page, items.Length);
        Select(b, u, "contestfilter", "Rodzaj konkursu", new[] { ("Wszystkie", "all", (string?)null), ("Proza", "Proza", null), ("Poezja", "Poezja", null), ("Inne", "Inne", null) });
        Select(b, u, "contestselect", "Wybierz konkurs", items.Skip(page * 20).Take(20).Select(x => (x.Title, x.Id, (string?)Day(x.Deadline))), 1);
        if (Admin(u))
        {
            b.WithButton("Ustaw powiadomienia", Id(u, "watch"), row: 2);
            if (store.HasContestWatch())
                b.WithButton("Wyłącz powiadomienia", Id(u, "unwatch"), ButtonStyle.Secondary, row: 2);
        }
        await Show(i, "✍ Konkursy literackie", $"{items.Length} otwartych naborów z datą końcową • aktualizacja katalogu: {Safe(feed.Updated)}\n[Otwórz pełny katalog]({ContestCatalog.Site})\nSprawdź regulamin u organizatora; data aktualizacji nie oznacza ponownej weryfikacji.", b);
    }
    private async Task ContestDetail(SocketInteraction i, SocketGuildUser u, string id)
    {
        var feed = await contests.GetAsync();
        var x = feed.Entries.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Konkurs zniknął z katalogu.");
        var b = Back(u, "contest");
        if (x.Deadline >= Today)
        {
            var access = FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Reminders, (IGuildUser)u);
            if (access.Allowed)
                Select(b, u, "contestrem." + id, "Przypomnij przed terminem", new[] { ("Dzień wcześniej", "1", (string?)null), ("3 dni wcześniej", "3", null), ("Tydzień wcześniej", "7", null) });
            else if (Admin(u))
                b.WithButton("🔒 Przypomnienia wyłączone", Id(u, "contestrem." + id), disabled: true, row: 0);
        }
        await Show(i, "✍ " + x.Title, $"Termin: **{Day(x.Deadline)}** • {Safe(x.DeadlineType)}\n{Safe(x.Category)}\n\n{Safe(x.Summary)}\n\n{Safe(x.Length)}\n\n[Regulamin / źródło]({x.Link.Replace(")", "%29").Replace(" ", "%20")})", b);
    }
    private async Task Error(SocketInteraction i, Exception e)
    {
        logger.LogWarning("Social interaction failed: {Type}", e.GetType().Name);
        var message = e is ArgumentException ? BookIdentity.Clip(e.Message, 500) : "Nie udało się wykonać operacji. Spróbuj ponownie.";
        try
        {
            if (i.HasResponded)
                await i.FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None);
            else
                await i.RespondAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex) { logger.LogWarning("Social response failed: {Type}", ex.GetType().Name); }
    }
}
