using System.Globalization;
using System.Text.Json;
namespace OazaBot.Infrastructure;

public sealed record ThreadSettings(string Template = "Dyskusja – {user}", int ArchiveMinutes = 1440, string Welcome = "");
public sealed record Reminder(int Id, ulong Owner, ulong Channel, DateTimeOffset Due, string Text, int Attempts = 0, int RepeatMinutes = 0, DateTimeOffset? Scheduled = null);
public sealed record ReminderDelivery(int Id, ulong Owner, string Text, DateTimeOffset Expires);
public sealed record DailySettings(ulong Channel, string Time, string LastDate = "");
public sealed record Book(int Id, ulong Owner, string Title, string Author, int Pages, DateTimeOffset Finished, string Status = "przeczytana", int Progress = 0, int? Rating = null, string Note = "", string? Isbn = null, string? CoverUrl = null, string? Source = null, string? ExternalId = null, string? SourceUrl = null, int? OriginalRating = null);
public sealed record Proposal(int Id, ulong Owner, string Title, string Author, string? Isbn = null, string? CoverUrl = null, string? SourceUrl = null);
public sealed record ClubResult(string Name, DateTimeOffset Closed, List<Proposal> Proposals, Dictionary<int,int> Counts);
public sealed class CommunityData
{
    public Dictionary<ulong, ThreadSettings> Threads { get; set; } = [];
    public List<Reminder> Reminders { get; set; } = [];
    public List<ReminderDelivery> ReminderDeliveries { get; set; } = [];
    public DailySettings? Daily { get; set; }
    public List<string> Questions { get; set; } = [];
    public int NextQuestion { get; set; }
    public List<Book> Books { get; set; } = [];
    public List<Proposal> Proposals { get; set; } = [];
    public Dictionary<ulong, int> Votes { get; set; } = [];
    public HashSet<ulong> ClubSubscribers { get; set; } = [];
    public Dictionary<ulong,string> ClubNotified { get; set; } = [];
    public bool VotingOpen { get; set; }
    public string RoundId { get; set; } = Guid.NewGuid().ToString("N");
    public string RoundName { get; set; } = "Klub książki";
    public DateTimeOffset? VotingDeadline { get; set; }
    public List<ClubResult> ClubHistory { get; set; } = [];
    public Dictionary<string,int> ReadingGoals { get; set; } = [];
    public int NextId { get; set; } = 1;
}

// A separate versioned JSON file keeps the v0.1 channel configuration intact.
// All reads return detached snapshots, and writes are serialized and atomically replaced.
public sealed class CommunityStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private CommunityData _data;
    public CommunityStore(string path)
    {
        _path = Path.GetFullPath(path);
        _data = File.Exists(_path)
            ? JsonSerializer.Deserialize<CommunityData>(File.ReadAllText(_path)) ?? throw new InvalidDataException("Invalid community data")
            : new CommunityData();
    }
    private CommunityData Clone() => JsonSerializer.Deserialize<CommunityData>(JsonSerializer.Serialize(_data))!;
    public T Read<T>(Func<CommunityData,T> read) { lock (_gate) return read(Clone()); }
    public T Change<T>(Func<CommunityData,T> change)
    {
        lock (_gate)
        {
            var next = Clone();
            var result = change(next);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(next));
                File.Move(temp, _path, true);
                _data = next;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return result;
        }
    }
}

public static class CommunityRules
{
    public static bool ValidArchive(int minutes) => minutes is 60 or 1440 or 4320 or 10080;
    public static string Render(string template, string username, string channel) =>
        template.Replace("{user}", username, StringComparison.Ordinal).Replace("{channel}", channel, StringComparison.Ordinal);
    public static string ThreadName(string template, string username, string channel)
    {
        var value = Render(template, username, channel).Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (value.Length == 0) value = "Dyskusja";
        return value.Length > 100 ? value[..(char.IsHighSurrogate(value[99]) ? 99 : 100)] : value;
    }
    public static bool TryTime(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    public static bool TryDate(string text, out DateTimeOffset date) =>
        DateTimeOffset.TryParseExact(text, "yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    public static bool DailyDue(DailySettings daily, DateTimeOffset local) =>
        TryTime(daily.Time, out var time) && TimeOnly.FromDateTime(local.DateTime) >= time &&
        daily.LastDate != local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static int AddReminder(CommunityData d, ulong owner, ulong channel, DateTimeOffset due, string text, int repeatMinutes = 0)
    {
        if (d.Reminders.Count(x => x.Owner == owner) >= 20) throw new InvalidOperationException("Limit 20 aktywnych przypomnień.");
        var id = d.NextId++;
        d.Reminders.Add(new Reminder(id, owner, channel, due, text, RepeatMinutes:repeatMinutes, Scheduled:due));
        return id;
    }
    public static bool CancelReminder(CommunityData d, int id, ulong owner, bool admin) =>
        d.Reminders.RemoveAll(x => x.Id == id && (x.Owner == owner || (admin && x.Channel != 0))) > 0;
    public static bool Vote(CommunityData d, ulong user, int proposal)
    {
        if (!d.VotingOpen || (d.VotingDeadline is { } deadline && deadline <= DateTimeOffset.UtcNow) || !d.Proposals.Any(x => x.Id == proposal)) return false;
        d.Votes[user] = proposal;
        return true;
    }
    public static (int Count, long Pages) Stats(CommunityData d, ulong owner, int year)
    {
        var books = d.Books.Where(x => x.Owner == owner && x.Status == "przeczytana" && x.Finished.Year == year).ToArray();
        return (books.Length, books.Sum(x => (long)x.Pages));
    }

    public static bool TryLocalDate(string text, TimeZoneInfo zone, out DateTimeOffset result)
    {
        if (TryDate(text,out result)) return true;
        if (!DateTime.TryParseExact(text,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var time) ||
            zone.IsInvalidTime(time) || zone.IsAmbiguousTime(time)) return false;
        result = new DateTimeOffset(time,zone.GetUtcOffset(time));
        return true;
    }
    public static int RepeatInterval(string value) => value.Trim().ToLowerInvariant() switch
    {
        "" or "raz" => 0, "codziennie" => 1440, "cotygodniowo" => 10080,
        _ => throw new ArgumentException("Powtarzanie: raz, codziennie lub cotygodniowo.")
    };
    public static Reminder? NextReminder(Reminder reminder, DateTimeOffset now)
    {
        if (reminder.RepeatMinutes <= 0) return null;
        var scheduled = reminder.Scheduled ?? reminder.Due;
        var elapsed = Math.Max(0, (now-scheduled).TotalMinutes);
        var next = scheduled.AddMinutes((Math.Floor(elapsed/reminder.RepeatMinutes)+1)*reminder.RepeatMinutes);
        return reminder with { Due=next, Scheduled=next, Attempts=0 };
    }
    public static string BookStatus(string text) => text.Trim().ToLowerInvariant() switch
    {
        "tbr" or "planowana" => "planowana", "czytam" or "czytana" => "czytana",
        "przeczytana" => "przeczytana", "porzucona" => "porzucona",
        _ => throw new ArgumentException("Status: planowana, czytana, przeczytana lub porzucona.")
    };
    public static string GoalKey(ulong user,int year) => $"{user}:{year}";
    public static bool CloseVoting(CommunityData d, DateTimeOffset now)
    {
        if (!d.VotingOpen) return false;
        d.VotingOpen=false; d.VotingDeadline=null;
        d.ClubHistory.Add(new ClubResult(d.RoundName,now,d.Proposals.ToList(),
            d.Proposals.ToDictionary(p=>p.Id,p=>d.Votes.Values.Count(v=>v==p.Id))));
        return true;
    }
}