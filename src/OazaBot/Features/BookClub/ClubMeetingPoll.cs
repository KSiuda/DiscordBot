using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub;

// A single poll belongs to the currently selected reading. Closed polls retain aggregates only.
public sealed record ClubMeetingPoll(string Id, int BookId, DateTimeOffset[] Options, Dictionary<ulong, int[]> Votes,
    int? Selected = null, int[]? FinalCounts = null)
{
    public bool Open => Selected is null;
    public ClubMeetingPoll Snapshot() => this with { Options = [.. Options], Votes = Votes.ToDictionary(x => x.Key, x => x.Value.ToArray()), FinalCounts = FinalCounts?.ToArray() };
    public int[] Counts() => FinalCounts?.ToArray() ?? Enumerable.Range(0, Options.Length).Select(i => Votes.Values.Count(v => v.Contains(i))).ToArray();
}
public static class ClubMeetingPollRules
{
    public static ClubMeetingPoll? Current(CommunityData d) => d.MeetingPoll is { } poll && poll.BookId == d.CurrentClubBook?.Id ? poll : null;
    public static ClubMeetingPoll Create(CommunityData d, string dates, TimeZoneInfo zone, DateTimeOffset now)
    {
        RequireEnabled(d);
        if (d.Integrations.PendingClubEvent is not null)
            throw new ArgumentException("Najpierw odzyskaj lub zwolnij rezerwację wydarzenia.");
        if (d.CurrentClubBook is not { } book)
            throw new ArgumentException("Najpierw wybierz aktualną lekturę.");
        if (Current(d)?.Open == true)
            throw new ArgumentException("Najpierw zakończ lub anuluj bieżącą ankietę.");
        if (d.Meeting?.BookId == book.Id)
            throw new ArgumentException("Spotkanie ma już wydarzenie Discorda.");
        var lines = dates.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length is < 2 or > 10)
            throw new ArgumentException("Podaj od 2 do 10 terminów, każdy w osobnym wierszu.");
        var options = new List<DateTimeOffset>();
        foreach (var line in lines)
        {
            if (!CommunityRules.TryLocalDate(line, zone, out var date) || date <= now || date > now.AddYears(1))
                throw new ArgumentException("Każdy termin musi być przyszły: RRRR-MM-DD GG:mm (czas polski; przy zmianie czasu podaj offset).");
            if (options.Contains(date))
                throw new ArgumentException("Terminy nie mogą się powtarzać.");
            options.Add(date);
        }
        var poll = new ClubMeetingPoll(Guid.NewGuid().ToString("N"), book.Id, options.Order().ToArray(), new());
        d.MeetingPoll = poll;
        return poll;
    }
    private static void RequireEnabled(CommunityData d)
    {
        if (!d.Integrations.Club.MeetingPoll)
            throw new ArgumentException("Ankiety terminów są wyłączone.");
    }
    private static ClubMeetingPoll RequireOpen(CommunityData d, string id)
    {
        RequireEnabled(d);
        var p = Current(d);
        if (p is null || p.Id != id || !p.Open)
            throw new ArgumentException("Ankieta nie jest już aktywna. Otwórz aktualny panel.");
        return p;
    }
    public static void Vote(CommunityData d, string id, ulong owner, int[] options, DateTimeOffset now)
    {
        var p = RequireOpen(d, id);
        if (owner == 0 || options.Distinct().Count() != options.Length || options.Any(i => i < 0 || i >= p.Options.Length || p.Options[i] <= now))
            throw new ArgumentException("Wybierz dostępne przyszłe terminy.");
        if (options.Length == 0)
        {
            p.Votes.Remove(owner);
            return;
        }
        if (!p.Votes.ContainsKey(owner) && p.Votes.Count >= 5000)
            throw new ArgumentException("Osiągnięto limit ankiety.");
        p.Votes[owner] = options.Order().ToArray();
    }
    public static DateTimeOffset Select(CommunityData d, string id, int index, DateTimeOffset now)
    {
        var p = RequireOpen(d, id);
        if (d.Integrations.PendingClubEvent is not null)
            throw new ArgumentException("Najpierw odzyskaj lub zwolnij rezerwację wydarzenia.");
        if (index < 0 || index >= p.Options.Length || p.Options[index] <= now)
            throw new ArgumentException("Wybierz przyszły termin.");
        if (d.Meeting?.BookId == p.BookId)
            throw new ArgumentException("Spotkanie ma już wydarzenie Discorda.");
        d.MeetingPoll = p with
        {
            Selected = index,
            FinalCounts = p.Counts(),
            Votes = new()
        };
        return p.Options[index];
    }
    public static void Cancel(CommunityData d, string id)
    {
        RequireOpen(d, id);
        d.MeetingPoll = null;
    }
    public static DateTimeOffset? SelectedDate(CommunityData d)
    {
        var p = Current(d);
        return p?.Selected is int i && i >= 0 && i < p.Options.Length ? p.Options[i] : null;
    }
    public static DateTimeOffset[]? OwnAvailability(CommunityData d, ulong owner)
        => Current(d) is { } p && p.Votes.TryGetValue(owner, out var votes) ? votes.Where(i => i >= 0 && i < p.Options.Length).Select(i => p.Options[i]).ToArray() : null;
}
