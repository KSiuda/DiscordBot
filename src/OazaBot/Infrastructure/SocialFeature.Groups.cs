using Discord;
using Discord.WebSocket;
using OazaBot.Features.Bingo;
using OazaBot.Features.Challenges;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;
namespace OazaBot.Infrastructure;

public sealed partial class SocialFeature
{
    private SocketTextChannel Channel(SocketGuildUser u, ulong id, bool create = false)
    {
        var ch = u.Guild.GetTextChannel(id);
        if (ch is null || ch.GetType() != typeof(SocketTextChannel) || !u.GetPermissions(ch).ViewChannel || !u.GetPermissions(ch).SendMessages)
            throw new ArgumentException("Kanał niedostępny.");
        if (create)
        {
            var bot = u.Guild.CurrentUser.GetPermissions(ch);
            if (!u.GetPermissions(ch).CreatePublicThreads || !bot.CreatePublicThreads || !bot.ViewChannel || !bot.SendMessages || !bot.SendMessagesInThreads)
                throw new ArgumentException("Ty i bot potrzebujecie uprawnień do tworzenia i używania publicznych wątków.");
        }
        return ch;
    }
    private bool VisibleBuddy(SocketGuildUser u, BuddyGroup g)
    {
        var ch = u.Guild.GetTextChannel(g.Channel);
        return ch is not null && u.GetPermissions(ch).ViewChannel && u.GetPermissions(ch).SendMessages;
    }
    private async Task Buddies(SocketInteraction i, SocketGuildUser u, int page)
    {
        var list = store.ReadSocial(d => d.Social.Buddies.Where(x => !x.Closed && VisibleBuddy(u, x)).OrderByDescending(x => x.Id).ToArray());
        var b = Back(u, store.ReadIntegrations().Club.CommunityDiscoveryHome ? "activities" : "home");
        if (Can(u, store.ReadAccess(), Feature.Library))
            b.WithButton("Utwórz wspólną lekturę", Id(u, "buddycreate"), ButtonStyle.Success, row: 1);
        page = Page(b, u, "buddypage", page, list.Length);
        Select(b, u, "buddyselect", "Wybierz lekturę", list.Skip(page * 20).Take(20).Select(x => (x.Title, x.Id.ToString(), (string?)x.Author)));
        await Show(i, "🤝 Buddy Read", list.Length == 0 ? "Brak aktywnych wspólnych lektur. Utwórz pierwszą z własnej biblioteczki." : $"{list.Length} aktywnych lektur. Dołączając, udostępniasz swój postęp pozostałym uczestnikom.", b);
    }
    private async Task BuddyDetail(SocketInteraction i, SocketGuildUser u, int id)
    {
        var data = store.ReadSocial(d => d.Social);
        var g = SocialRules.Buddy(data, id);
        Channel(u, g.Channel);
        var members = data.BuddyMembers.Where(x => x.Group == id).ToArray();
        var joined = members.Any(x => x.User == u.Id);
        var b = Back(u, "buddy");
        if (!g.Closed)
        {
            b.WithButton(joined ? "Opuść" : "Dołącz i udostępnij postęp", Id(u, (joined ? "buddyleave." : "buddyjoin.") + id), joined ? ButtonStyle.Secondary : ButtonStyle.Success, row: 0);
            if (joined)
                b.WithButton("Zapisz postęp", Id(u, "buddyprogress." + id), row: 0);
            if (g.Owner == u.Id || Admin(u))
            {
                if (g.Thread == 0)
                    b.WithButton("Utwórz publiczny wątek", Id(u, "buddythread." + id), row: 1);
                b.WithButton("Zakończ lekturę", Id(u, "confirm.buddy." + id), ButtonStyle.Danger, row: 1);
            }
        }
        var body = $"{Safe(g.Author)}\nUczestnicy: {members.Length} • {(g.Closed ? "zakończona" : "aktywna")}\n" + (g.Thread > 0 ? $"Dyskusja (publiczna dla kanału): <#{g.Thread}>\n" : "");
        if (joined)
            body += "\n**Postęp uczestników (widoczny dla członków grupy)**\n" + string.Join("\n", members.Take(30).Select(m => $"• {Safe(u.Guild.GetUser(m.User)?.DisplayName ?? "Czytelnik")}: {m.Progress}%"));
        await Show(i, "🤝 " + Safe(g.Title), body, b);
    }
    private async Task PickBook(SocketInteraction i, SocketGuildUser u, string mode, int board, int cell, int page)
    {
        FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
        var books = await library.ReadAsync(u.Id, d => d.Books.OrderByDescending(x => x.Id).ToArray());
        if (mode == "bingo")
        {
            var (b, entries) = store.ReadBingo(board, u.Id);
            books = BingoV2Rules.AvailableBooks(b, u.Id, cell, books, entries, Today);
        }
        var parent = mode == "bingo" ? "board." + board : "buddy";
        var buttons = Back(u, parent);
        page = Page(buttons, u, $"pick.{mode}.{board}.{cell}", page, books.Length);
        Select(buttons, u, $"pickbook.{mode}.{board}.{cell}", "Wybierz książkę", books.Skip(page * 20).Take(20).Select(x => (x.Title, x.Id.ToString(), (string?)x.Author)));
        await Show(i, "📚 Wybierz książkę", books.Length == 0 ? "Brak pasujących książek. Dodaj książkę w biblioteczce." : $"{books.Length} książek • strona {page + 1}", buttons);
    }
    private async Task Boards(SocketInteraction i, SocketGuildUser u, int page, string filter = "all")
    {
        var advanced = store.ReadIntegrations().Club.AdvancedBingo;
        if (!advanced && filter != "all")
            throw new ArgumentException("Rozbudowane filtry są wyłączone.");
        var list = store.ReadSocial(d => BingoV2Rules.Filter(d.Social.Boards, filter, Today));
        var b = Back(u, store.ReadIntegrations().Club.CommunityDiscoveryHome ? "activities" : "home");
        if (advanced)
            Select(b, u, "bingofilter", "Filtr: " + (filter switch
            {
                "active" => "Aktywne",
                "upcoming" => "Nadchodzące",
                "ended" => "Zakończone",
                _ => "Wszystkie"
            }), new[] { ("Wszystkie", "all", (string?)null), ("Aktywne", "active", null), ("Nadchodzące", "upcoming", null), ("Zakończone", "ended", null) }, 2);
        page = Page(b, u, advanced ? "bingofilterpage." + filter : "bingopage", page, list.Length);
        Select(b, u, "boardselect", "Wybierz planszę", list.Skip(page * 20).Take(20).Select(x => (x.Name, x.Id.ToString(), (string?)$"{Day(x.Start)} – {Day(x.End)}")));
        if (Admin(u))
        {
            b.WithButton("Nowa plansza", Id(u, "boardcreate"), ButtonStyle.Success, row: 1);
            if (advanced)
                b.WithButton("Szablony i własny okres", Id(u, "boardtemplates"), ButtonStyle.Primary, row: 1);
        }
        await Show(i, "🎲 Bingo", list.Length == 0 ? "Nie ma jeszcze plansz. Organizator może utworzyć 3×3 lub 5×5." : "Wybierz planszę i uzupełnij pola ukończonymi książkami. Dopasowanie kategorii deklarujesz samodzielnie.", b);
    }
    private async Task BoardDetail(SocketInteraction i, SocketGuildUser u, int id)
    {
        var (board, entries) = store.ReadBingo(id, u.Id);
        var b = Back(u, "bingo").WithButton("Generuj grafikę", Id(u, "graphic." + id), row: 1);
        if (!board.Closed && Today >= board.Start && Today <= board.End)
        {
            Select(b, u, "cell." + id, "Wybierz pole", board.Categories.Select((x, k) => (x, k.ToString(), (string?)(entries.Any(e => e.Cell == k) ? "Uzupełnione" : "Puste"))));
        }
        if (entries.Length > 0)
            Select(b, u, "clearcell." + id, "Usuń przypisanie", entries.Select(e => (board.Categories[e.Cell], e.Cell.ToString(), (string?)e.Title)), 2);
        if (Admin(u) && !board.Closed)
            b.WithButton("Zamknij planszę", Id(u, "confirm.board." + id), ButtonStyle.Danger, row: 1);
        var body = $"{Day(board.Start)} – {Day(board.End)} • {entries.Length}/{board.Categories.Length} • Linie: {SocialRules.Lines(board, entries)}\n" + (store.ReadIntegrations().Club.AdvancedBingo || board.Theme is not null ? BingoV2Rules.Grid(board, entries) + "\n\n" : "\n") + string.Join("\n", board.Categories.Select((x, k) => $"{(entries.Any(e => e.Cell == k) ? "✓" : "□")} {Safe(x)}" + (entries.FirstOrDefault(e => e.Cell == k) is { } e ? $" — {Safe(Clip(e.Title, 60))}" : "")));
        await Show(i, "🎲 " + board.Name, body, b);
    }
    private async Task Challenges(SocketInteraction i, SocketGuildUser u, int page, string filter = "all")
    {
        var advanced = store.ReadIntegrations().Club.AdvancedChallenges;
        if (!advanced && filter != "all")
            throw new ArgumentException("Rozbudowane filtry są wyłączone.");
        var list = store.ReadSocial(d => ChallengeV2Rules.Filter(d.Social.Challenges, u.Id, filter, Today));
        var b = Back(u, store.ReadIntegrations().Club.CommunityDiscoveryHome ? "activities" : "home").WithButton("Nowe wyzwanie", Id(u, "challengecreate"), ButtonStyle.Success, row: 1);
        if (advanced)
        {
            b.WithButton("Własny okres i kryterium", Id(u, "challengeadvanced"), ButtonStyle.Primary, row: 1);
            Select(b, u, "challengefilter", "Filtr: " + (filter switch
            {
                "active" => "Aktywne",
                "upcoming" => "Nadchodzące",
                "ended" => "Zakończone",
                "mine" => "Moje",
                _ => "Wszystkie"
            }), new[] { ("Wszystkie", "all", (string?)null), ("Aktywne", "active", null), ("Nadchodzące", "upcoming", null), ("Zakończone", "ended", null), ("Utworzone przeze mnie", "mine", null) }, 2);
        }
        page = Page(b, u, advanced ? "challengefilterpage." + filter : "challengepage", page, list.Length);
        Select(b, u, "challengeselect", "Wybierz wyzwanie", list.Skip(page * 20).Take(20).Select(x => (x.Name, x.Id.ToString(), (string?)((x.Group ? "Grupowe" : "Osobiste") + " • " + (ChallengeV2Rules.Status(x, Today) switch { "active" => "aktywne", "upcoming" => "nadchodzące", _ => "zakończone" })))));
        await Show(i, "🏆 Wyzwania", $"{list.Length} wyzwań • strona {page + 1}\nPostęp jest liczony z ukończonych książek w wybranym okresie. W grupie Twój wkład wchodzi do wspólnej sumy." + (advanced ? "\nWłasny okres pozwala wybrać dokładne daty; osobiste wyzwania mogą liczyć różnych autorów lub dni z ukończoną książką." : ""), b);
    }
    private async Task ChallengeDetail(SocketInteraction i, SocketGuildUser u, int id)
    {
        var (c, members) = store.ReadSocial(d => { var c = SocialRules.Challenge(d.Social, id, u.Id); return (c, d.Social.ChallengeMembers.Where(m => m.Challenge == id).Select(m => m.User).ToHashSet()); });
        var joined = members.Contains(u.Id);
        var b = Back(u, "challenge");
        var today = Today;
        var status = ChallengeV2Rules.Status(c, today);
        var body = $"{(c.Group ? "Grupowe" : "Osobiste")} • {Day(c.Start)} – {Day(c.End)}\nStan: {(status == "active" ? "aktywne" : status == "upcoming" ? "nadchodzące" : "zakończone")}\nCel: {c.Target} {ChallengeV2Rules.Unit(c)}";
        if (joined)
        {
            var end = ChallengeV2Rules.EffectiveEnd(c, today);
            long progress = 0;
            HashSet<ulong> Eligible() => members.Where(memberId => u.Guild.GetUser(memberId) is { } member && !member.IsBot && Can(member, store.ReadAccess(), Feature.Challenges)).ToHashSet();
            HashSet<ulong>? eligible = null;
            if (end >= c.Start)
            {
                if (c.Group)
                {
                    eligible = Eligible();
                    var totals = await SharedTotals(eligible, c.Start, end);
                    progress = c.Pages ? totals.Pages : totals.Books;
                }
                else
                    progress = await library.ReadAsync(u.Id, d => ChallengeV2Rules.PersonalProgress(c, u.Id, d.Books, today));
            }
            var valid = store.ReadSocial(d => d.Social.Challenges.Any(x => x == c) && d.Social.ChallengeMembers.Where(m => m.Challenge == id).Select(m => m.User).ToHashSet().SetEquals(members));
            if (!valid || !Can(u, store.ReadAccess(), Feature.Challenges) || eligible is not null && !eligible.SetEquals(Eligible()))
                throw new ArgumentException("Wyzwanie, dostęp lub skład grupy się zmieniły. Odśwież panel.");
            var filled = (int)Math.Clamp(Math.Floor(10d * progress / c.Target), 0, 10);
            body += $"\nPostęp: **{progress}/{c.Target}**\n" + new string('■', filled) + new string('□', 10 - filled) + $" {Math.Min(100, Math.Floor(100d * progress / c.Target))}%" + (progress >= c.Target ? " • Cel osiągnięty!" : "");
            if (c.Group)
                body += $"\nUczestnicy: {members.Count}";
        }
        if (c.Metric == ChallengeMetric.CompletionDays)
            body += "\nDni ukończenia nie oznaczają dni faktycznego czytania.";
        if (c.Group && joined)
            b.WithButton("Wycofaj swój wkład", Id(u, "challengeleave." + id), row: 0);
        if (!c.Closed && today <= c.End)
        {
            if (c.Group && !joined)
                b.WithButton("Dołącz do wspólnego celu", Id(u, "challengejoin." + id), row: 0);
            if (u.Id == c.Owner || c.Group && Admin(u))
                b.WithButton("Zakończ", Id(u, "confirm.challenge." + id), ButtonStyle.Danger, row: 0);
        }
        await Show(i, "🏆 " + c.Name, body, b);
    }
    private readonly SemaphoreSlim _threads = new(1, 1);
    private async Task CreateThread(SocketInteraction i, SocketGuildUser u, int id)
    {
        if (!await _threads.WaitAsync(TimeSpan.FromSeconds(2)))
            throw new ArgumentException("Spróbuj ponownie za chwilę.");
        try
        {
            var g = store.ReadSocial(d => SocialRules.Buddy(d.Social, id));
            if (g.Owner != u.Id && !Admin(u) || g.Closed)
                throw new ArgumentException("Brak uprawnień.");
            if (g.Thread == 0)
            {
                var ch = Channel(u, g.Channel, true);
                var thread = await ch.CreateThreadAsync(Clip("Buddy Read – " + g.Title, 100), ThreadType.PublicThread, (ThreadArchiveDuration)1440);
                await store.ChangeSocialAsync(d => { int k = d.Social.Buddies.FindIndex(x => x.Id == id && !x.Closed); if (k < 0) throw new ArgumentException("Lektura zakończona."); d.Social.Buddies[k] = d.Social.Buddies[k] with { Thread = thread.Id }; return true; });
            }
        }
        finally { _threads.Release(); }
        await BuddyDetail(i, u, id);
    }
    private async Task Close(SocketInteraction i, SocketGuildUser u, string kind, int id)
    {
        await store.ChangeSocialAsync(d =>
        {
            if (kind == "buddy")
            {
                var g = SocialRules.Buddy(d.Social, id);
                if (g.Owner != u.Id && !Admin(u))
                    throw new ArgumentException("Brak uprawnień.");
                int k = d.Social.Buddies.FindIndex(x => x.Id == id);
                d.Social.Buddies[k] = g with
                {
                    Closed = true
                };
            }
            else if (kind == "board")
            {
                RequireAdmin(u);
                var b = SocialRules.Board(d.Social, id);
                d.Social.Boards[d.Social.Boards.FindIndex(x => x.Id == id)] = b with
                {
                    Closed = true
                };
            }
            else if (kind == "challenge")
            {
                var c = SocialRules.Challenge(d.Social, id, u.Id);
                if (c.Owner != u.Id && !(c.Group && Admin(u)))
                    throw new ArgumentException("Brak uprawnień.");
                d.Social.Challenges[d.Social.Challenges.FindIndex(x => x.Id == id)] = c with
                {
                    Closed = true,
                    ClosedOn = Today,
                    End = Today < c.End && Today >= c.Start ? Today : c.End
                };
            }
            else
                throw new ArgumentException("Nieznana operacja.");
            if (Admin(u))
                CommunityStore.RecordAdmin(d, u.Id, "Zamknięcie " + kind, id.ToString());
            return true;
        });
        await Render(i, u, kind switch
        {
            "board" => "bingo",
            _ => kind
        });
    }
}
