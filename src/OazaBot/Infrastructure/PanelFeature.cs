using Discord;
using System.Globalization;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.DiscordTransport.Components;
using OazaBot.Features.Library.Interactions;
using OazaBot.Features.BookClub.Interactions;
namespace OazaBot.Infrastructure;

// Every action is checked against the current guild, user and permissions.
// No session state is required: component IDs encode the owner and action.
public sealed partial class PanelFeature(BotSettings settings, CommunityFeature community, CommunityStore store, LibraryRepository library, ChannelStore channels, CatalogFeature catalogUi, ILogger<PanelFeature> logger)
{
    private sealed record Field(string Id, string Label, bool Required = true, int Max = 100);
    private sealed record Action(string Module, string Id, string Label, Field[] Fields, bool Admin = false);
    private static Field F(string id, string label, bool required = true, int max = 100) => new(id, label, required, max);
    private static readonly Action[] Actions = [
        new("books","szukaj","Dodaj z katalogu (Google Books / Open Library)",[F("query","Tytuł, autor lub ISBN",true,180)]),
        new("books","dodaj","Dodaj ręcznie",[F("tytul","Tytuł",true,180),F("autor","Autor",true,120),F("strony","Liczba stron (opcjonalnie)",false),F("status","Status",false)]),
        new("books","lista","Przeglądaj książki",[]),
        new("books","postep","Zapisz postęp",[F("id","ID książki"),F("strony","Przeczytane strony")]),
        new("books","status","Zmień status",[F("id","ID książki"),F("status","Nowy status")]),
        new("books","ocena","Oceń książkę",[F("id","ID książki"),F("ocena","Ocena 1–10"),F("notatka","Notatka",false,1000)]),
        new("books","szczegoly","Szczegóły",[F("id","ID książki")]),
        new("books","usun","Usuń książkę",[F("id","ID książki do usunięcia")]),
        new("books","cel","Ustaw cel",[F("ksiazki","Liczba książek"),F("rok","Rok",false)]),
        new("books","cel-wlasny","Własny cel",[F("ksiazki","Liczba książek"),F("rok","Rok",false)]),
        new("books","statystyki","Statystyki",[F("rok","Rok",false)]),
        new("books","strony","Uzupełnij liczbę stron",[F("id","Książka"),F("strony","Liczba stron")]),
        new("books","import","Import Goodreads",[]),
        new("books","export","Eksport CSV",[]),
        new("books","discussions","Odkrywaj dyskusje do moich lektur",[]),
        new("books","discussionsearch","Szukaj powiązanych dyskusji",[]),
        new("books","linkpost","Powiąż własny post z książką",[F("url","Odnośnik do własnego postu",true,200),F("title","Tytuł",true,180),F("author","Autor",true,120),F("isbn","ISBN (opcjonalnie)",false,30)]),
        new("books","unlinkpost","Odłącz własny post",[F("url","Odnośnik do własnego postu",true,200)]),
        new("books","linkreference","Powiąż wiadomość lub wątek",[F("url","Odnośnik do wiadomości lub wątku",true,200),F("title","Tytuł",true,180),F("author","Autor",true,120),F("isbn","ISBN (opcjonalnie)",false,30)]),
        new("books","unlinkreference","Odłącz wiadomość lub wątek",[F("url","Odnośnik do wiadomości lub wątku",true,200)]),
        new("reminders","dodaj","Za określony czas",[F("minuty","Za jaki czas"),F("tekst","Treść",true,500),F("cykl","raz / codziennie / cotygodniowo",false)]),
        new("reminders","termin","Na konkretną datę",[F("data","Dzień"),F("tekst","Treść",true,500),F("cykl","Powtarzanie",false)]),

        new("reminders","dodaj-dowolny","Za dowolną liczbę minut",[F("minuty","Liczba minut"),F("tekst","Treść",true,500),F("cykl","Powtarzanie",false)]),
        new("reminders","lista","Moje przypomnienia",[]),
        new("reminders","anuluj","Usuń przypomnienie",[F("id","ID przypomnienia")]),
        new("reminders","termin-grupowy","Przypomnienie grupowe",[F("kanal","Kanał"),F("data","Dzień"),F("tekst","Treść",true,500),F("cykl","Powtarzanie",false)],true),

        new("reminders","lista-grupowa","Przypomnienia grupowe",[],true),
        new("club","proponuj","Dodaj propozycję ręcznie",[F("tytul","Tytuł",true,180),F("autor","Autor",true,120)]),
        new("club","lista","Przeglądaj propozycje i wyniki",[]),
        new("club","terminy","Ankieta terminów spotkania",[]),
        new("club","terminy-admin","Zarządzaj ankietą terminów",[],true),
        new("club","ankieta-termin","Otwórz ankietę terminów",[F("terminy","Terminy: po jednym w wierszu",true,500)],true),
        new("club","szukaj","Zaproponuj z katalogu",[F("query","Tytuł, autor lub ISBN",true,180)]),
        new("club","unvote","Wycofaj głos",[]),
        new("club","subscribe","Powiadomienia klubowe",[]),
        new("club","visibility","Widoczność wyników",[],true),
        new("club","current","Ustaw aktualną lekturę",[],true),
        new("club","wycofaj","Wycofaj propozycję",[F("id","ID propozycji")]),
        new("club","historia","Historia głosowań",[]),
        new("club","archiwum","Archiwum lektur",[]),
        new("club","archiwum-odzyskaj","Odzyskaj kartę archiwalną",[F("wiadomosc","ID wiadomości bota",true,20)],true),
        new("club","archiwum-zwolnij","Zwolnij rezerwację archiwum",[F("potwierdz","Po sprawdzeniu kanału wpisz USUŃ",true,4)],true),
        new("club","archiwum-dodaj","Dodaj starszą lekturę do archiwum",[F("tytul","Tytuł",true,180),F("autor","Autor",true,120),F("miesiac","Miesiąc (RRRR-MM)",true,7),F("okladka","Adres HTTPS okładki (opcjonalnie)",false,500)],true),
        new("club","otworz","Otwórz głosowanie",[F("nazwa","Nazwa rundy",false),F("koniec","Termin RRRR-MM-DD GG:mm",false)],true),
        new("club","karta","Opublikuj głosowanie",[F("kanal","Kanał")],true),
        new("club","karta-miesiaca","Opublikuj / odśwież książkę miesiąca",[],true),
        new("club","ogloszenie-spotkania","Opublikuj ogłoszenie o spotkaniu",[],true),
        new("club","odzyskaj-ogloszenie","Odzyskaj publikację",[F("wiadomosc","ID wiadomości bota",true,20)],true),
        new("club","zwolnij-ogloszenie","Zwolnij rezerwację ogłoszenia",[F("potwierdz","Po sprawdzeniu kanału wpisz USUŃ",true,4)],true),
        new("club","odzyskaj-karte","Odzyskaj kartę książki miesiąca",[F("wiadomosc","ID wiadomości bota",true,20)],true),
        new("club","zwolnij-karte","Zwolnij rezerwację publikacji",[F("potwierdz","Po sprawdzeniu kanału wpisz USUŃ",true,4)],true),
        new("club","wyniki","Opublikuj wyniki",[F("kanal","Kanał")],true),
        new("club","zamknij","Zamknij głosowanie",[],true),
        new("club","reset","Rozpocznij nową rundę",[],true),
        new("club","moderuj","Usuń propozycję",[],true),
        new("club","dyskusja","Ustaw kanał dyskusji",[F("kanal","Kanał")],true),
        new("club","wydarzenie-glosowe","Utwórz spotkanie głosowe",[F("minuty","Czas trwania w minutach",true,4),F("nazwa","Nazwa wydarzenia",false,100),F("start","Termin (pomiń jeśli ustalony)",false,40)],true),
        new("club","odzyskaj-wydarzenie","Odzyskaj wydarzenie",[F("wydarzenie","ID wydarzenia bota",true,20)],true),
        new("club","zwolnij-wydarzenie","Zwolnij rezerwację wydarzenia",[F("potwierdz","Po sprawdzeniu Discorda wpisz USUŃ",true,4)],true),
        new("club","odlacz-wydarzenie","Odłącz wydarzenie",[F("potwierdz","Wpisz ODŁĄCZ (nie usunie wydarzenia)",true,6)],true),
        new("club","wydarzenie","Utwórz spotkanie",[F("nazwa","Nazwa"),F("start","RRRR-MM-DD GG:mm"),F("minuty","Czas trwania w minutach"),F("miejsce","Miejsce lub link")],true),
        new("daily","dodaj","Dodaj pytanie",[F("tekst","Pytanie",true,500)],true),
        new("daily","lista","Lista pytań",[],true),
        new("daily","usun","Usuń pytanie",[F("numer","Numer pytania")],true),
        new("daily","ustaw","Ustaw publikację",[F("kanal","Kanał"),F("godzina","Godzina publikacji")],true),
        new("daily","wylacz","Wyłącz publikację",[],true),
        new("daily","edytuj","Edytuj pytanie",[F("numer","Pytanie"),F("tekst","Nowa treść",true,500)],true),
        new("daily","teraz","Opublikuj teraz",[],true),
        new("threads","enable","Włącz na kanale",[F("kanal","Kanał")],true),
        new("threads","disable","Wyłącz na kanale",[F("kanal","Kanał")],true),
        new("threads","settings","Konfiguruj kanał",[F("kanal","Kanał")],true)
    ];
    private static readonly Dictionary<string, string> Routes = new() { { "oaza", "home" }, { "biblioteczka", "books" }, { "przypomnienia", "reminders" }, { "klub", "club" }, { "administracja", "admin" }, { "pomoc", "help" } };
    public static bool IsCommand(string name) => Routes.ContainsKey(name);
    public static IEnumerable<SlashCommandBuilder> Commands() => Routes.Select(p =>
    {
        var b = new SlashCommandBuilder().WithName(p.Key).WithDescription("Otwórz prywatny panel OazaBota");
        if (p.Value == "admin")
            b.WithDefaultMemberPermissions(GuildPermission.ManageGuild);
        return b;
    });
    private static bool Admin(SocketGuildUser user) => user.GuildPermissions.ManageGuild;
    private bool ClubAdmin(SocketGuildUser user) => FeatureAccessService.CanManageClub(store, user);
    private bool CanExecuteAdminAction(Action action, SocketGuildUser user) => Admin(user) ||
        action.Module == "club" && !FeatureAccessService.ClubActionRequiresServerAdmin(action.Id) && ClubAdmin(user);
    private static string Id(ulong owner, string kind, string value) => $"panel:{owner}:{kind}:{value}";
    private static string Clip(string s, int n) => s.Length <= n ? s : s[..(char.IsHighSurrogate(s[n - 1]) ? n - 1 : n)];
    private static Embed EmbedFor(string title, string description) => new EmbedBuilder().WithTitle(Clip(title, 250)).WithDescription(Clip(description, 4000)).WithColor(new Color(0xD6A34A)).WithFooter("Oaza Czytelników • panel prywatny").Build();
    private async Task<(Embed, MessageComponent)> Render(SocketGuildUser user, string route, string? result = null)
    {
        var b = PanelRows.Create();
        string title, description;
        if (route == "cluboptions")
        {
            title = "⚙️ Opcjonalne funkcje";
            description = "Wybierz kategorię. Każde ustawienie jest niezależne; wyłączenie zachowuje dane i konfigurację.\n\n" +
                string.Join("\n", OptionSections.All.Select(x => $"• **{x.Label}** — {x.Options.Length} ustawień"));
            int row = 0;
            foreach (var section in OptionSections.All)
                b.WithButton(section.Label, Id(user.Id, "nav", section.Route), row: row++ / 2);
            b.WithButton("Integracje", Id(user.Id, "nav", "integrations"), ButtonStyle.Secondary, row: 2);
        }
        else if (OptionSections.IsSection(route))
        {
            var section = OptionSections.Get(route);
            var state = store.ReadIntegrations();
            var settings = state.Club;
            var policy = store.ReadAccess();
            title = "⚙️ " + section.Label;
            var definitions = ClubOptions.Definitions.Where(x => section.Options.Contains(x.Option)).ToArray();
            description = string.Join("\n", definitions.Select(x => $"**{x.Label}** — {settings.Label(x)}\n{FeatureDependencies.OptionStatus(policy, state, x.Option, (slot, id) => ServerIntegrationService.Inspect(user.Guild, slot, id).Ready)}"));
            var menu = new SelectMenuBuilder().WithCustomId(Id(user.Id, "action", route)).WithPlaceholder("Wybierz ustawienie");
            foreach (var x in definitions)
                menu.AddOption(x.Label, x.Option.ToString(), Clip(FeatureDependencies.OptionStatus(policy, state, x.Option, (slot, id) => ServerIntegrationService.Inspect(user.Guild, slot, id).Ready), 100));
            b.WithSelectMenu(menu, row: 0);
            b.WithButton("Wszystkie kategorie", Id(user.Id, "nav", "cluboptions"), ButtonStyle.Secondary, row: 1);
            b.WithButton("Integracje", Id(user.Id, "nav", "integrations"), ButtonStyle.Secondary, row: 1);
        }
        else if (route == "integrations")
        {
            title = "🔗 Integracje z serwerem";
            var settings = store.ReadIntegrations();
            description = "Powiąż bota z istniejącymi kanałami i rolami. Zapis nie publikuje wiadomości ani nie tworzy kanałów.\n\n" + string.Join("\n", ServerIntegrationRules.Definitions.Select(x =>
            {
                var id = settings.Get(x.Slot);
                var status = ServerIntegrationService.Inspect(user.Guild, x.Slot, id);
                var target = id == 0 ? "—" : x.Kind == IntegrationKind.Role ? $"<@&{id}>" : $"<#{id}>";
                return $"{(status.Ready ? "✅" : id == 0 ? "⚪" : "⚠️")} **{x.Label}**: {target} — {status.Description}";
            }));
            var menu = new SelectMenuBuilder().WithCustomId(Id(user.Id, "action", "integrations")).WithPlaceholder("Wybierz powiązanie do edycji");
            foreach (var x in ServerIntegrationRules.Definitions)
                menu.AddOption(x.Label, x.Slot.ToString());
            b.WithSelectMenu(menu, row: 0);
            description += $"\n\nPowiązane posty książkowe: {settings.BookPosts.Count}.";
            b.WithButton("Sprawdź uprawnienia", Id(user.Id, "nav", "integrations"), row: 1);
            b.WithButton("Opcjonalne funkcje", Id(user.Id, "nav", "cluboptions"), row: 1);
            b.WithButton("Powiąż post z książką", Id(user.Id, "nav", "integrationlink"), row: 2);
            b.WithButton("Usuń powiązanie", Id(user.Id, "nav", "integrationunlink"), row: 2);
            b.WithButton("Odzyskaj kartę postu", Id(user.Id, "nav", "integrationpostcard"), row: 2);
        }
        else if (route == "home" || route == "admin" || route == "help")
        {
            title = route == "admin" ? "⚙ Administracja" : route == "help" ? "Pomoc" : "🌴 Oaza Czytelników";
            description = route == "admin" ? AdminSummary(user) : route == "help" ? BotHelp.Build(store.ReadAccess(), ((IGuildUser)user).RoleIds, Admin(user)) : await HomeSummary(user);
            if (route == "home")
            {
                AddAccessButton(b, user, Feature.Library, "books", 0);
                AddAccessButton(b, user, Feature.Reminders, "reminders", 0);
                AddAccessButton(b, user, Feature.BookClub, "club", 0);
                if (FeatureDependencies.Social(store.ReadAccess(), store.ReadIntegrations(), user))
                    b.WithButton(store.ReadIntegrations().Club.CommunityDiscoveryHome ? "Odkrywaj Oazę" : "Społeczność", $"social:{user.Id}:home", ButtonStyle.Primary, row: 1);
                b.WithButton("Pomoc", Id(user.Id, "nav", "help"), row: 1);
                b.WithButton("Prywatność", $"privacy:{user.Id}:home", ButtonStyle.Secondary, row: 1);
                if (Admin(user))
                    b.WithButton("Administracja", Id(user.Id, "nav", "admin"), row: 1);
            }
            else if (route == "help")
            {
                AddAccessButton(b, user, Feature.Library, "books", 0);
                AddAccessButton(b, user, Feature.Reminders, "reminders", 0);
                AddAccessButton(b, user, Feature.BookClub, "club", 0);
                if (FeatureDependencies.Social(store.ReadAccess(), store.ReadIntegrations(), user))
                    b.WithButton(store.ReadIntegrations().Club.CommunityDiscoveryHome ? "Odkrywaj Oazę" : "Społeczność", $"social:{user.Id}:home", ButtonStyle.Primary, row: 1);
                if (Admin(user))
                    b.WithButton("Administracja", Id(user.Id, "nav", "admin"), row: 1);
            }
            else if (route == "admin")
            {
                b.WithButton("Automatyczne wątki", Id(user.Id, "nav", "threads"), row: 1).WithButton("Role i uprawnienia", $"access:{user.Id}:home", row: 1).WithButton("Integracje", Id(user.Id, "nav", "integrations"), row: 1);
                b.WithButton("Pytanie dnia", Id(user.Id, "nav", "daily"), row: 0);
                AddAccessButton(b, user, Feature.BookClub, "clubadmin", 0, "Zarządzaj klubem");
                AddAccessButton(b, user, Feature.Reminders, "reminderadmin", 0, "Przypomnienia grupowe");
            }
        }
        else if (route == "clubadmin")
        {
            title = "⚙️ Zarządzanie klubem";
            description = ClubSummary(user, true) + "\n\nCo chcesz teraz zrobić?";
            b.WithButton("Rundy i głosowania", Id(user.Id, "nav", "clubround"), row: 0)
                .WithButton("Lektura i spotkania", Id(user.Id, "nav", "clubmeeting"), row: 0)
                .WithButton("Archiwum i historia", Id(user.Id, "nav", "clubarchive"), row: 1);
            if (Admin(user))
                b.WithButton("Odzyskiwanie publikacji", Id(user.Id, "nav", "clubrecovery"), row: 1);
        }
        else
        {
            title = route switch
            {
                "books" => "📚 Biblioteczka",
                "reminders" => "🔔 Przypomnienia prywatne",
                "reminderadmin" => "🔔 Przypomnienia grupowe",
                "club" => "📖 Klub książki",
                "clubadmin" => "⚙ Zarządzanie klubem",
                "clubround" => "🗳️ Rundy i głosowania",
                "clubmeeting" => "📅 Lektura i spotkania",
                "clubarchive" => "📚 Archiwum i historia",
                "clubrecovery" => "🔧 Odzyskiwanie publikacji",
                "threads" => "💬 Automatyczne wątki",
                _ => "❓ Pytanie dnia"
            };
            description = "Wybierz operację z listy.";
            if (route == "books")
                description = await library.ReadAsync(user.Id, d => { var own = d.Books.ToArray(); return $"Przeczytane: {own.Count(x => x.Status == "przeczytana")} • Czytam: {own.Count(x => x.Status == "czytana")} • Planowane: {own.Count(x => x.Status == "planowana")}"; });
            if (route == "books")
            {
                description += "\nWybierz półkę lub wyszukaj książkę.";
                if (FeatureDependencies.NextRead(store.ReadAccess(), store.ReadIntegrations(), ((IGuildUser)user).RoleIds, Admin(user), (slot, id) => FeatureDependencies.Visible(user, slot, id)))
                    b.WithButton("Pick My Next Read", $"social:{user.Id}:nextlist.0", row: 1);
                if (store.ReadIntegrations().Club.CommunityDiscoveryHome && FeatureDependencies.Social(store.ReadAccess(), store.ReadIntegrations(), user))
                    b.WithButton("Odkrywaj Oazę", $"social:{user.Id}:home", row: 1);
                var decision = FeatureAccessService.Evaluate(store.ReadAccess(), Feature.RandomTbr, (IGuildUser)user);
                if (FeatureAccessService.ShowButton(decision, Admin(user)))
                    b.WithButton(decision.Allowed ? "Losuj z TBR" : "🔒 Losuj z TBR", $"social:{user.Id}:tbr", disabled: !decision.Allowed, row: 1);
            }
            if (route == "club" || ClubPanelSections.IsSection(route))
                description = ClubSummary(user, route != "club");
            if (route is "reminders" or "reminderadmin")
                description = ReminderSummary(user, route == "reminderadmin");
            if (route == "daily")
                description = DailySummary();
            if (route == "threads")
                description = ThreadSummary();
            var menu = new SelectMenuBuilder().WithCustomId(Id(user.Id, "action", route)).WithPlaceholder("Wybierz operację");
            var available = Actions.Where(a => a.Module == Module(route) &&
                (ClubPanelSections.IsSection(route) ? ClubPanelSections.Allows(route, a.Id, a.Admin) : route is "club" or "reminders" ? !a.Admin : route == "reminderadmin" ? a.Admin : !a.Admin || Admin(user)) &&
                (!a.Admin || CanExecuteAdminAction(a, user)) && Visible(a, user)).ToArray();
            foreach (var a in available)
                menu.AddOption(a.Label, a.Id);
            if (available.Length > 0)
                b.WithSelectMenu(menu, row: 0);
            else
                description += "\n\nBrak dostępnych operacji w tej sekcji. Wróć do panelu organizatora.";
            if (route == "club")
            {
                var d = store.Read(d => d);
                if (d.VotingOpen && d.Proposals.Count > 0 && (d.VotingDeadline is null || d.VotingDeadline > DateTimeOffset.UtcNow))
                {
                    int row = 1;
                    foreach (var group in d.Proposals.Chunk(25))
                    {
                        var votes = new SelectMenuBuilder().WithCustomId(Id(user.Id, "vote", d.RoundId + "-" + row)).WithPlaceholder("Zagłosuj na książkę");
                        foreach (var p in group)
                            votes.AddOption(Clip(p.Title, 100), p.Id.ToString(), Clip(p.Author, 100));
                        b.WithSelectMenu(votes, row: row++);
                    }
                }
            }
        }
        if (route == "club" && ClubAdmin(user))
            b.WithButton("Zarządzaj klubem", Id(user.Id, "nav", "clubadmin"), ButtonStyle.Secondary, row: 3);
        if (ClubPanelSections.IsSection(route))
            b.WithButton("Zarządzaj klubem", Id(user.Id, "nav", "clubadmin"), ButtonStyle.Secondary, row: 3);
        if (route == "clubadmin")
            b.WithButton("Panel uczestnika", Id(user.Id, "nav", "club"), ButtonStyle.Secondary, row: 3);
        if (Admin(user) && (OptionSections.IsSection(route) || route is ("daily" or "threads" or "clubadmin" or "reminderadmin" or "integrations" or "cluboptions")))
            b.WithButton("Administracja", Id(user.Id, "nav", "admin"), ButtonStyle.Secondary, row: 3);
        if (route != "home" && FeatureDependencies.Home(store.ReadAccess(), store.ReadIntegrations(), user))
            b.WithButton("Menu główne", Id(user.Id, "nav", "home"), ButtonStyle.Secondary, row: 3);
        b.WithButton("Zamknij", Id(user.Id, "close", "x"), ButtonStyle.Secondary, row: 3);
        var body = result is null ? description : description + "\n\n" + result;
        var embed = EmbedFor(title, body);
        if (route == "club" && store.Read(d => CatalogJson.SafeCover(d.CurrentClubBook?.CoverUrl)) is { } cover)
            embed = new EmbedBuilder().WithTitle(title).WithDescription(Clip(body, 4000)).WithColor(new Color(0xD6A34A)).WithFooter("Oaza Czytelników • panel prywatny").WithThumbnailUrl(cover).Build();
        return (embed, PanelRows.Build(b));
    }
    private void AddAccessButton(ComponentBuilder b, SocketGuildUser u, Feature feature, string route, int row, string? label = null)
    {
        var decision = FeatureAccessService.Evaluate(store.ReadAccess(), feature, (IGuildUser)u);
        if (!FeatureAccessService.ShowButton(decision, Admin(u)))
            return;
        b.WithButton((decision.Allowed ? "" : "🔒 ") + (label ?? FeatureAccessService.Label(feature)), Id(u.Id, "nav", route), disabled: !decision.Allowed, row: row);
    }
    private bool Authorized(SocketInteraction i, out SocketGuildUser user)
    {
        user = (i.User as SocketGuildUser)!;
        return i.GuildId == settings.GuildId && user is not null;
    }
    private static string[] Parse(string id) => id.Split(':');
    private static bool Owner(string[] parts, SocketGuildUser user) => parts.Length == 4 && parts[0] == "panel" && parts[1] == user.Id.ToString();
    private static string Module(string route) => route switch { "clubadmin" or "clubround" or "clubmeeting" or "clubarchive" or "clubrecovery" => "club", "reminderadmin" => "reminders", _ => route };
    private static bool ActionMatchesRoute(Action action, string route) => ClubPanelSections.IsSection(route) ? ClubPanelSections.Allows(route, action.Id, action.Admin) : route switch { "reminderadmin" => action.Admin, "reminders" => !action.Admin, _ => true };
    private bool AllowedRoute(string route, SocketGuildUser user) => route switch
    {
        var r when OptionSections.IsSection(r) => Admin(user),
        "clubadmin" or "clubround" or "clubmeeting" or "clubarchive" => ClubAdmin(user),
        "clubrecovery" => ClubAdmin(user) && Admin(user),
        "admin" or "daily" or "threads" or "reminderadmin" or "integrations" or "cluboptions" => Admin(user),
        _ => Routes.ContainsValue(route)
    };
    public async Task OpenAsync(SocketSlashCommand command)
    {
        try
        {
            if (!Authorized(command, out var user) || !AllowedRoute(Routes[command.Data.Name], user))
            {
                await command.RespondAsync("Brak dostępu.", ephemeral: true);
                return;
            }
            await InteractionTelemetry.ObserveAsync(command, command.DeferAsync(ephemeral: true));
            var (embed, components) = await Render(user, Routes[command.Data.Name]);
            await command.ModifyOriginalResponseAsync(m => { m.Embed = embed; m.Components = components; m.AllowedMentions = AllowedMentions.None; });
        }
        catch (Exception ex) { logger.LogWarning(ex, "Panel open failed"); if (!command.HasResponded) await command.RespondAsync("Nie udało się otworzyć panelu.", ephemeral: true); else await command.ModifyOriginalResponseAsync(m => m.Content = "Nie udało się otworzyć panelu."); }
    }
    public async Task HandleComponentAsync(SocketMessageComponent component)
    {
        try
        {
            var p = Parse(component.Data.CustomId);
            if (!Authorized(component, out var user) || !Owner(p, user))
            {
                await component.RespondAsync("Brak dostępu.", ephemeral: true);
                return;
            }
            if (p[2] == "nav" && p[3] == "integrationpostcard")
            {
                if (!Admin(user))
                    throw new ArgumentException("Brak dostępu.");
                await component.RespondWithModalAsync(new ModalBuilder().WithTitle("Odzyskaj kartę postu").WithCustomId(Id(user.Id, "modal", "integrations.postcard"))
                    .AddTextInput("Odnośnik do postu", "url", maxLength: 200)
                    .AddTextInput("ID wiadomości lub USUŃ po sprawdzeniu", "value", maxLength: 20).Build());
                return;
            }
            if (p[2] == "nav" && p[3] is "integrationlink" or "integrationunlink")
            {
                if (!Admin(user))
                    throw new ArgumentException("Brak dostępu.");
                var link = p[3] == "integrationlink";
                var modal = new ModalBuilder().WithTitle(link ? "Powiąż post z książką" : "Usuń powiązanie postu").WithCustomId(Id(user.Id, "modal", link ? "integrations.link" : "integrations.unlink"));
                modal.AddTextInput("Odnośnik do postu", "url", maxLength: 200);
                if (link)
                {
                    modal.AddTextInput("Tytuł książki", "title", maxLength: 180);
                    modal.AddTextInput("Autor", "author", maxLength: 120);
                    modal.AddTextInput("ISBN (opcjonalnie)", "isbn", required: false, maxLength: 30);
                }
                await component.RespondWithModalAsync(modal.Build());
                return;
            }
            if (p[2] == "action" && (p[3] == "cluboptions" || OptionSections.IsSection(p[3])))
            {
                if (!Admin(user) || !ClubOptions.TryOption(component.Data.Values.SingleOrDefault(), out var option) || !OptionSections.Allows(p[3], option))
                    throw new ArgumentException("Brak dostępu lub nieznana opcja.");
                var definition = ClubOptions.Definitions.Single(x => x.Option == option);
                var modal = new ModalBuilder().WithTitle(Clip(definition.Label, 45)).WithCustomId(Id(user.Id, "modal", "cluboptions." + option));
                var current = store.ReadIntegrations().Club.Value(option);
                if (definition.Numeric)
                    modal.AddTextInput($"Wartość (0–{definition.Maximum})", "value", value: current, maxLength: definition.Maximum.ToString().Length);
                else
                    modal.AddSelectMenu("Stan funkcji", "value", new List<SelectMenuOptionBuilder>{
                    new SelectMenuOptionBuilder().WithLabel("Włączone").WithValue("1").WithDefault(current=="1"),
                    new SelectMenuOptionBuilder().WithLabel("Wyłączone").WithValue("0").WithDefault(current=="0")});
                await component.RespondWithModalAsync(modal.Build());
                return;
            }
            if (p[2] == "action" && p[3] == "integrations")
            {
                if (!Admin(user) || !ServerIntegrationRules.TrySlot(component.Data.Values.SingleOrDefault(), out var slot))
                    throw new ArgumentException("Brak dostępu lub nieznane powiązanie.");
                var definition = ServerIntegrationRules.Definition(slot);
                var modal = new ModalBuilder().WithTitle(definition.Label).WithCustomId(Id(user.Id, "modal", "integrations." + slot));
                if (definition.Kind == IntegrationKind.Role)
                    modal.AddSelectMenu("Rola", "target", placeholder: "Wybierz istniejącą rolę", type: ComponentType.RoleSelect, minValues: 0, maxValues: 1, required: false);
                else
                    modal.AddSelectMenu("Kanał", "target", placeholder: "Wybierz istniejący kanał", type: ComponentType.ChannelSelect, channelTypes: [definition.Kind switch { IntegrationKind.Forum => ChannelType.Forum, IntegrationKind.Voice => ChannelType.Voice, _ => ChannelType.Text }], minValues: 0, maxValues: 1, required: false);
                modal.AddTextInput("Aby usunąć powiązanie, wpisz USUŃ", "clear", required: false, maxLength: 4);
                await component.RespondWithModalAsync(modal.Build());
                return;
            }
            if (await HandleUxAsync(component, user, p))
                return;
            if (p[2] == "close")
            {
                await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                await component.DeleteOriginalResponseAsync();
                return;
            }
            if (p[2] == "nav" && AllowedRoute(p[3], user))
            {
                await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                var (e, c) = await Render(user, p[3]);
                await Finish(component, e, c);
                return;
            }
            if (p[2] == "vote")
            {
                await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
                var round = p[3].Split('-')[0];
                var ok = int.TryParse(component.Data.Values.SingleOrDefault(), out int id) && await store.ChangeAsync(d => d.RoundId == round && CommunityRules.Vote(d, user.Id, id));
                var (e, c) = await Render(user, "club", ok ? "✓ Zapisano głos." : "Głosowanie niedostępne.");
                await component.ModifyOriginalResponseAsync(m => { m.Embed = e; m.Components = c; m.AllowedMentions = AllowedMentions.None; });
                return;
            }
            if (p[2] != "action")
                throw new ArgumentException("Nieznana operacja.");
            if (!AllowedRoute(p[3], user))
                throw new ArgumentException("Brak dostępu.");
            var action = Actions.SingleOrDefault(a => a.Module == Module(p[3]) && a.Id == component.Data.Values.SingleOrDefault());
            if (action is null || !ActionMatchesRoute(action, p[3]) || (action.Admin && !CanExecuteAdminAction(action, user)) || !Visible(action, user))
                throw new ArgumentException("Operacja niedostępna na tym etapie.");
            if (await StartUxAsync(component, user, action))
                return;
            if (action.Fields.Length > 0)
            {
                var modal = new ModalBuilder().WithTitle(Clip(action.Label, 45)).WithCustomId(Id(user.Id, "modal", p[3] + "." + action.Id));
                foreach (var field in action.Fields)
                    BuildField(modal, action, field);
                await component.RespondWithModalAsync(modal.Build());
                return;
            }
            await InteractionTelemetry.ObserveAsync(component, component.DeferAsync());
            var result = await community.ExecutePanelAsync(action.Module, new ActionArgs(action.Id, new Dictionary<string, object?>()), user);
            var (embed, components) = await Render(user, p[3], result);
            await component.ModifyOriginalResponseAsync(m => { m.Content = ""; m.Embed = embed; m.Components = components; m.AllowedMentions = AllowedMentions.None; });
        }
        catch (Exception ex) { await Error(component, ex); }
    }
    public async Task HandleModalAsync(SocketModal modal)
    {
        try
        {
            var p = Parse(modal.Data.CustomId);
            if (!Authorized(modal, out var user) || !Owner(p, user) || p[2] != "modal")
                throw new ArgumentException("Brak dostępu.");
            if (p[3].StartsWith("cluboptions.", StringComparison.Ordinal))
            {
                if (!Admin(user) || !ClubOptions.TryOption(p[3]["cluboptions.".Length..], out var option))
                    throw new ArgumentException("Brak dostępu lub nieznana opcja.");
                var field = modal.Data.Components.SingleOrDefault(x => x.CustomId == "value");
                var value = field?.Values?.SingleOrDefault() ?? field?.Value ?? "";
                await InteractionTelemetry.ObserveAsync(modal, modal.DeferAsync());
                await ClubOptions.ChangeAsync(store, user.Id, option, value.Trim());
                var (e, c) = await Render(user, OptionSections.RouteFor(option), "Zapisano ustawienie.");
                await Finish(modal, e, c);
                return;
            }
            if (p[3] == "integrations.postcard")
            {
                if (!Admin(user))
                    throw new ArgumentException("Brak dostępu.");
                string Get(string key) => modal.Data.Components.SingleOrDefault(x => x.CustomId == key)?.Value?.Trim() ?? "";
                await InteractionTelemetry.ObserveAsync(modal, modal.DeferAsync());
                var message = await _postCards.RecoverAsync(user, Get("url"), Get("value"));
                var (e, c) = await Render(user, "integrations", message);
                await Finish(modal, e, c);
                return;
            }
            if (p[3] is "integrations.link" or "integrations.unlink")
            {
                if (!Admin(user))
                    throw new ArgumentException("Brak dostępu.");
                string Get(string key) => modal.Data.Components.SingleOrDefault(x => x.CustomId == key)?.Value ?? "";
                await InteractionTelemetry.ObserveAsync(modal, modal.DeferAsync());
                string message;
                if (p[3] == "integrations.link")
                {
                    await ConnectedContentService.LinkAsync(store, user, Get("url"), ConnectedBook.Create(Get("title"), Get("author"), Get("isbn")));
                    message = "Powiązano post. Żadna wiadomość na forum nie została zmieniona.";
                }
                else
                {
                    var removed = await ConnectedContentService.UnlinkAsync(store, user, Get("url"));
                    message = removed ? "Usunięto powiązanie, nie post." : "Nie znaleziono powiązania.";
                }
                var (e, c) = await Render(user, "integrations", message);
                await modal.ModifyOriginalResponseAsync(m => { m.Content = ""; m.Embed = e; m.Components = c; m.AllowedMentions = AllowedMentions.None; });
                return;
            }
            if (p[3].StartsWith("integrations.", StringComparison.Ordinal))
            {
                if (!Admin(user) || !ServerIntegrationRules.TrySlot(p[3]["integrations.".Length..], out var slot))
                    throw new ArgumentException("Brak dostępu lub nieznane powiązanie.");
                var target = modal.Data.Components.SingleOrDefault(x => x.CustomId == "target")?.Values?.SingleOrDefault();
                var clear = modal.Data.Components.SingleOrDefault(x => x.CustomId == "clear")?.Value?.Trim();
                ulong id = 0;
                if (!string.IsNullOrEmpty(target))
                {
                    if (!string.IsNullOrEmpty(clear) || !ulong.TryParse(target, out id) || id == 0)
                        throw new ArgumentException("Wybierz kanał lub rolę albo usuń powiązanie.");
                }
                else if (clear != "USUŃ")
                    throw new ArgumentException("Wybierz kanał lub rolę albo wpisz USUŃ.");
                await InteractionTelemetry.ObserveAsync(modal, modal.DeferAsync());
                var status = await ServerIntegrationService.SetAsync(store, user.Guild, slot, id, user.Id, user);
                var (e, c) = await Render(user, "integrations", id == 0 ? "Usunięto powiązanie." : "Zapisano powiązanie. " + status.Description);
                await modal.ModifyOriginalResponseAsync(m => { m.Content = ""; m.Embed = e; m.Components = c; m.AllowedMentions = AllowedMentions.None; });
                return;
            }
            if (p[3] is "books.linkreference" or "books.unlinkreference")
            {
                FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)user);
                string Get(string field) => modal.Data.Components.SingleOrDefault(x => x.CustomId == field)?.Value ?? "";
                await InteractionTelemetry.ObserveAsync(modal, modal.DeferAsync());
                var service = new BookDiscussionService(store);
                string message;
                if (p[3] == "books.linkreference")
                {
                    await service.LinkAsync(user, Get("url"), ConnectedBook.Create(Get("title"), Get("author"), Get("isbn")));
                    message = "Zapisano powiązanie.";
                }
                else
                    message = await service.UnlinkAsync(user, Get("url")) ? "Odłączono powiązanie." : "Nie znaleziono własnego powiązania.";
                var (e, c) = await Render(user, "books", message);
                await Finish(modal, e, c);
                return;
            }
            if (p[3] is "books.linkpost" or "books.unlinkpost")
            {
                if (!FeatureAccessService.Evaluate(store.ReadAccess(), Feature.Library, (IGuildUser)user).Allowed)
                    throw new ArgumentException("Brak dostępu do biblioteczki.");
                string Get(string field) => modal.Data.Components.SingleOrDefault(x => x.CustomId == field)?.Value ?? "";
                await InteractionTelemetry.ObserveAsync(modal, modal.DeferAsync());
                string message;
                if (p[3] == "books.linkpost")
                {
                    await ConnectedContentService.LinkOwnAsync(store, user, Get("url"), ConnectedBook.Create(Get("title"), Get("author"), Get("isbn")));
                    message = "Powiązano post z książką. Nie zmieniono treści postu ani biblioteczki.";
                }
                else
                {
                    var removed = await ConnectedContentService.UnlinkOwnAsync(store, user, Get("url"));
                    message = removed ? "Odłączono post od książki. Sam post pozostał na forum." : "Post nie miał powiązania.";
                }
                var (e, c) = await Render(user, "books", message);
                await Finish(modal, e, c);
                return;
            }
            if (await HandleUxModalAsync(modal, user, p[3]))
                return;
            var route = p[3].Split('.')[0];
            if (!AllowedRoute(route, user))
                throw new ArgumentException("Brak dostępu.");
            var action = Actions.SingleOrDefault(a => a.Module == Module(route) && a.Id == p[3].Split('.').Last());
            if (action is null || !ActionMatchesRoute(action, route) || (action.Admin && !CanExecuteAdminAction(action, user)))
                throw new ArgumentException("Brak dostępu.");
            var values = modal.Data.Components.Select(c => (c.CustomId, Value: c.Values?.SingleOrDefault() ?? c.Value)).Where(c => !string.IsNullOrWhiteSpace(c.Value)).ToDictionary(c => c.CustomId, c => (object?)c.Value!.Trim());
            var actionId = NormalizeAction(action, values);
            if (action.Id == "reset" && (!values.TryGetValue("confirm", out var confirm) || !Equals(confirm, "RESET")))
                throw new ArgumentException("Nie potwierdzono resetu.");
            await InteractionTelemetry.ObserveAsync(modal, modal.DeferAsync());
            var result = await community.ExecutePanelAsync(action.Module, new ActionArgs(actionId, values), user);
            var (embed, components) = await Render(user, route, result);
            await modal.ModifyOriginalResponseAsync(m => { m.Embed = embed; m.Components = components; m.AllowedMentions = AllowedMentions.None; });
        }
        catch (Exception ex) { await Error(modal, ex); }
    }
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    private static List<SelectMenuOptionBuilder> Options(IEnumerable<(string Label, string Value)> items) => items.Select(x => new SelectMenuOptionBuilder().WithLabel(x.Label).WithValue(x.Value)).ToList();
    private static void Choice(ModalBuilder modal, string label, string id, IEnumerable<(string Label, string Value)> items, bool required = true)
        => modal.AddSelectMenu(label, id, Options(items), placeholder: "Wybierz z listy", minValues: required ? 1 : 0, maxValues: 1, required: required);
    private static void Clock(ModalBuilder modal, string hourId, string minuteId)
    {
        Choice(modal, "Godzina", hourId, Enumerable.Range(0, 24).Select(h => ($"{h:00}:00", h.ToString("00", CultureInfo.InvariantCulture))));
        Choice(modal, "Minuty", minuteId, Enumerable.Range(0, 12).Select(m => ($"{m * 5:00}", (m * 5).ToString("00", CultureInfo.InvariantCulture))));
    }
    private static void BuildField(ModalBuilder modal, Action action, Field field)
    {
        if (field.Id == "kanal")
        {
            modal.AddSelectMenu("Kanał tekstowy", "kanal", placeholder: "Wybierz kanał", type: ComponentType.ChannelSelect, channelTypes: [ChannelType.Text]);
            return;
        }
        if (field.Id == "cykl")
        {
            Choice(modal, "Powtarzanie", "cykl", [("Tylko raz", "raz"), ("Codziennie", "codziennie"), ("Co tydzień", "cotygodniowo"), ("Co miesiąc", "comiesiecznie")], false);
            return;
        }
        if (field.Id == "status")
        {
            var choices = new List<(string, string)> { ("Chcę przeczytać", "planowana"), ("Czytam", "czytana"), ("Przeczytana", "przeczytana"), ("Porzucona", "porzucona") };
            Choice(modal, "Status książki", "status", choices, field.Required);
            return;
        }
        if (field.Id == "ksiazki" && action.Id == "cel")
        {
            Choice(modal, "Cel książek", field.Id, new[] { 12, 24, 36, 50, 52, 75, 100, 150, 200 }.Select(n => ($"{n} książek", n.ToString())));
            return;
        }
        if (field.Id == "ksiazki")
        {
            modal.AddTextInput("Roczny cel książek", "ksiazki", placeholder: "np. 52", maxLength: 4);
            return;
        }
        if (field.Id == "rok")
        {
            var year = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw).Year;
            Choice(modal, "Rok", "rok", Enumerable.Range(0, 20).Select(n => ((year - n).ToString(), (year - n).ToString())), field.Required);
            return;
        }
        if (field.Id == "ocena")
        {
            Choice(modal, "Ocena", "ocena", Enumerable.Range(1, 10).Reverse().Select(n => ($"{n}/10", n.ToString())));
            return;
        }
        if (field.Id == "minuty" && action.Module == "reminders" && action.Id == "dodaj")
        {
            Choice(modal, "Za jaki czas", "minuty", [("5 minut", "5"), ("15 minut", "15"), ("30 minut", "30"), ("Godzinę", "60"), ("2 godziny", "120"), ("3 godziny", "180"), ("6 godzin", "360"), ("12 godzin", "720"), ("Dobę", "1440"), ("Tydzień", "10080")]);
            return;
        }
        if (field.Id == "data" && action.Module == "reminders" && action.Id is "termin" or "termin-grupowy")
        {
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw).DateTime);
            Choice(modal, "Dzień", "day", Enumerable.Range(0, 25).Select(n => { var day = today.AddDays(n); return ((n == 0 ? "Dzisiaj — " : n == 1 ? "Jutro — " : "") + day.ToString("dddd, d MMMM", Polish), day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); }));
            if (action.Id == "termin")
                Clock(modal, "hour", "minute");
            else
                modal.AddTextInput("Godzina", "clock", placeholder: "np. 18:30", maxLength: 5, required: true);
            return;
        }
        if (field.Id == "godzina" && action.Module == "daily")
        {
            Clock(modal, "hour", "minute");
            return;
        }
        var placeholder = field.Id switch
        {
            "data" or "start" or "koniec" => "np. 2026-12-15 18:30",
            "godzina" => "np. 18:30",
            "minuty" => "np. 45",
            "strony" => "np. 320",
            "rok" => "np. 2026",
            "tekst" => "Wpisz treść wiadomości",
            "tytul" => "np. Navola",
            _ => null
        };
        if (field.Id == "data" && action.Module == "books")
            placeholder = "np. 2026-12-15";
        modal.AddTextInput(field.Label, field.Id, field.Max > 200 ? TextInputStyle.Paragraph : TextInputStyle.Short, placeholder: placeholder, maxLength: field.Max, required: field.Required);
    }
    private static string NormalizeAction(Action action, Dictionary<string, object?> values)
    {
        string Get(string key) => values.GetValueOrDefault(key)?.ToString() ?? "";
        if (values.ContainsKey("day"))
        {
            var clock = values.ContainsKey("clock") ? Get("clock") : Get("hour") + ":" + Get("minute");
            values["data"] = Get("day") + " " + clock;
        }
        if (action.Module == "daily" && action.Id == "ustaw")
            values["godzina"] = Get("hour") + ":" + Get("minute");
        return action.Id switch
        {
            "termin-dowolny" => "termin",
            "termin-grupowy-dowolny" => "termin-grupowy",
            "dodaj-dowolny" => "dodaj",
            "cel-wlasny" => "cel",
            _ => action.Id
        };
    }
    private async Task Error(SocketInteraction interaction, Exception ex)
    {
        logger.LogWarning(ex, "Panel action failed");
        var message = ex is ArgumentException { ParamName: "row" } ? "Nie udało się wyświetlić panelu. Otwórz go ponownie." : ex is ArgumentException or FormatException or OverflowException or InvalidOperationException ? Clip(ex.Message, 1000) : "Nie udało się wykonać operacji.";
        try
        {
            if (interaction.HasResponded)
                await interaction.FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None);
            else
                await interaction.RespondAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception replyError) { logger.LogWarning(replyError, "Panel error response failed"); }
    }
}
