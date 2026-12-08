using System.Globalization;
using Discord;
using Discord.WebSocket;

namespace OazaBot.Infrastructure;

public enum ChallengeMetric
{
    Authors, CompletionDays
}
public static class ChallengeV2Rules
{
    public static bool TryPeriod(string input, DateOnly today, out DateOnly start, out DateOnly end)
    {
        start = default;
        end = default;
        var p = input.Split('/', StringSplitOptions.TrimEntries);
        return p.Length == 2 && DateOnly.TryParseExact(p[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start)
            && DateOnly.TryParseExact(p[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end)
            && ValidPeriod(start, end, today);
    }
    public static bool ValidPeriod(DateOnly start, DateOnly end, DateOnly today)
        => start >= today.AddYears(-1) && start <= today.AddYears(1) && end >= start && end <= start.AddYears(1) && end >= today;
    public static int Create(CommunityData d, ulong owner, string name, bool group, string unit, int target, DateOnly start, DateOnly end, DateOnly today)
    {
        if (!d.Integrations.Club.AdvancedChallenges)
            throw new ArgumentException("Rozbudowane wyzwania są wyłączone.");
        name = name.Trim();
        if (owner == 0 || name.Length is < 1 or > 100 || name.Any(char.IsControl) || !ValidPeriod(start, end, today))
            throw new ArgumentException("Nieprawidłowa nazwa lub okres.");
        ChallengeMetric? metric = unit switch
        {
            "books" or "pages" => null,
            "authors" => ChallengeMetric.Authors,
            "days" => ChallengeMetric.CompletionDays,
            _ => throw new ArgumentException("Nieznane kryterium.")
        };
        if (group && metric is not null)
            throw new ArgumentException("Autorzy i dni ukończenia są dostępne tylko w wyzwaniach osobistych.");
        if (metric == ChallengeMetric.CompletionDays && target > end.DayNumber - start.DayNumber + 1)
            throw new ArgumentException("Cel przekracza liczbę dni w okresie.");
        var id = SocialRules.CreateChallenge(d, owner, name, group, unit == "pages", target, start, end);
        if (metric is not null)
        {
            int index = d.Social.Challenges.FindIndex(x => x.Id == id);
            d.Social.Challenges[index] = d.Social.Challenges[index] with
            {
                Metric = metric
            };
        }
        return id;
    }
    public static DateOnly EffectiveEnd(ReadingChallenge c, DateOnly today)
    {
        var end = c.End < today ? c.End : today;
        return c.ClosedOn is { } closed && closed < end ? closed : end;
    }
    public static long PersonalProgress(ReadingChallenge c, ulong owner, IEnumerable<Book> books, DateOnly today)
    {
        if (c.Group || c.Owner != owner || owner == 0)
            throw new ArgumentException("To nie Twoje osobiste wyzwanie.");
        var end = EffectiveEnd(c, today);
        if (end < c.Start)
            return 0;
        var selected = books.Where(b => b.Owner == owner && SocialRules.FinishedIn(b, c.Start, end)).ToArray();
        return c.Metric switch
        {
            ChallengeMetric.Authors => selected.Where(b => !string.IsNullOrWhiteSpace(b.Author)).Select(b => BookIdentity.Normalize(b.Author)).Where(x => x.Length > 0).Distinct().LongCount(),
            ChallengeMetric.CompletionDays => selected.Select(SocialRules.Date).Distinct().LongCount(),
            null => c.Pages ? selected.Sum(b => (long)b.Pages) : selected.LongLength,
            _ => throw new ArgumentException("Nieznane kryterium.")
        };
    }
    public static string Unit(ReadingChallenge c) => c.Metric switch { ChallengeMetric.Authors => "różnych autorów", ChallengeMetric.CompletionDays => "dni z ukończoną książką", _ => c.Pages ? "stron" : "książek" };
    public static string Status(ReadingChallenge c, DateOnly today) => c.Closed || c.End < today ? "ended" : c.Start > today ? "upcoming" : "active";
    public static ReadingChallenge[] Filter(IEnumerable<ReadingChallenge> challenges, ulong viewer, string filter, DateOnly today)
    {
        if (filter is not ("all" or "active" or "upcoming" or "ended" or "mine"))
            throw new ArgumentException("Nieznany filtr.");
        return challenges.Where(c => c.Owner == viewer || c.Group)
            .Where(c => filter == "all" || filter == "mine" && c.Owner == viewer || Status(c, today) == filter)
            .OrderByDescending(c => c.Id).ToArray();
    }
}
public sealed partial class SocialFeature
{
    private async Task OpenAdvancedChallenge(SocketMessageComponent c, SocketGuildUser u)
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
    private async Task CreateAdvancedChallenge(SocketModal m, SocketGuildUser u, Func<string, string> get)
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
}
