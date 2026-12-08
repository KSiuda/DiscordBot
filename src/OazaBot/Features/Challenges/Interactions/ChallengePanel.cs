using Discord;
using Discord.WebSocket;
using OazaBot.Features.Library;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionArguments;

namespace OazaBot.Features.Challenges.Interactions;

internal sealed class ChallengePanel(CommunityStore store, LibraryRepository library, ReadingTotalsCache totalsCache)
{
    private static DateOnly Today => SocialRules.Today;

    public async Task Challenges(SocketInteraction i, SocketGuildUser u, int page, string filter = "all")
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
    public async Task ChallengeDetail(SocketInteraction i, SocketGuildUser u, int id)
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
                    var totals = await totalsCache.GetAsync(eligible, c.Start, end);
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

    public async Task OpenAdvancedChallenge(SocketMessageComponent c, SocketGuildUser u)
    {
        if (!store.ReadIntegrations().Club.AdvancedChallenges)
            throw new ArgumentException("Rozbudowane wyzwania są wyłączone.");
        var m = Modal(u, "challengeadvanced", "Nowe wyzwanie — własny okres").AddTextInput("Nazwa", "name", maxLength: 100);
        Choice(m, "Uczestnictwo", "group", new[] { ("Tylko dla mnie", "0"), ("Wspólny cel serwera", "1") });
        Choice(m, "Kryterium", "unit", new[] { ("Książki", "books"), ("Strony", "pages"), ("Różni autorzy (osobiste)", "authors"), ("Dni ukończenia (osobiste)", "days") });
        m.AddTextInput("Cel liczbowy", "target", maxLength: 7, placeholder: "np. 20");
        m.AddTextInput("Daty od / do (RRRR-MM-DD / RRRR-MM-DD)", "period", value: $"{Today:yyyy-MM-dd} / {Today.AddDays(29):yyyy-MM-dd}", maxLength: 25);
        await c.RespondWithModalAsync(m.Build());
    }
    public async Task CreateAdvancedChallenge(SocketModal m, SocketGuildUser u, Func<string, string> get)
    {
        var today = Today;
        if (!ChallengeV2Rules.TryPeriod(get("period"), today, out var start, out var end) || get("group") is not ("0" or "1"))
            throw new ArgumentException("Podaj poprawny okres: RRRR-MM-DD / RRRR-MM-DD (do roku, nie zakończony).");
        var id = await store.ChangeSocialAsync(d =>
        {
            FeatureAccessService.Require(d.Access, Feature.Challenges, (IGuildUser)u);
            return ChallengeV2Rules.Create(d, u.Id, get("name"), get("group") == "1", get("unit"), Num(get("target")), start, end, today);
        });
        await ChallengeDetail(m, u, id);
    }

    public async Task OpenChallengeFormAsync(SocketMessageComponent c, SocketGuildUser u)
    {
        var m = Modal(u, "challengecreate", "Nowe wyzwanie").AddTextInput("Nazwa", "name", maxLength: 100);
        Choice(m, "Uczestnictwo", "group", new[] { ("Tylko dla mnie", "0"), ("Wspólny cel serwera", "1") });
        Choice(m, "Jednostka", "unit", new[] { ("Książki", "books"), ("Strony", "pages") });
        m.AddTextInput("Liczba do osiągnięcia", "target", maxLength: 7, placeholder: "np. 20");
        Choice(m, "Czas trwania od dzisiaj", "days", new[] { ("Tydzień", "7"), ("Miesiąc", "30"), ("Kwartał", "90"), ("Rok", "365") });
        await c.RespondWithModalAsync(m.Build());
    }
}
