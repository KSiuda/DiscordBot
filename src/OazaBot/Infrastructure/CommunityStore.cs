using System.Globalization;
using System.Text.Json;
using OazaBot.Infrastructure.Persistence;
using OazaBot.Features.BookClub;
namespace OazaBot.Infrastructure;

public sealed record ThreadSettings(string Template = "Dyskusja – {user}", int ArchiveMinutes = 1440, string Welcome = "");
public sealed record Reminder(int Id, ulong Owner, ulong Channel, DateTimeOffset Due, string Text, int Attempts = 0, int RepeatMinutes = 0, DateTimeOffset? Scheduled = null, bool Paused = false, string? RepeatLocalTime = null, int RepeatDay = 0, string? ReadingSessionId = null);
public sealed record ReminderReservation(int DeliveryId);
public sealed record ReminderDelivery(int Id, ulong Owner, string Text, DateTimeOffset Expires, string? ReadingSessionId = null);
public sealed record ClubNotification(string RoundId, ulong Owner, int Attempts, DateTimeOffset Due);
public sealed record ClubDeliveryView(string RoundId, string RoundName, Proposal[] Proposals, bool NeedsEnqueue);
public sealed record DailySettings(ulong Channel, string Time, string LastDate = "", long PublicationRevision = 0);
public sealed record Book(int Id, ulong Owner, string Title, string Author, int Pages, DateTimeOffset Finished, string Status = "przeczytana", int Progress = 0, int? Rating = null, string Note = "", string? Isbn = null, string? CoverUrl = null, string? Source = null, string? ExternalId = null, string? SourceUrl = null, int? OriginalRating = null);
public sealed record Proposal(int Id, ulong Owner, string Title, string Author, string? Isbn = null, string? CoverUrl = null, string? SourceUrl = null);
public sealed record ClubMeeting(ulong EventId, int BookId, DateTimeOffset Start);
public sealed record ClubResult(string Name, DateTimeOffset Closed, List<Proposal> Proposals, Dictionary<int, int> Counts);
public sealed class CommunityData
{
    public HashSet<ulong> EnabledChannels { get; set; } = [];
    public Dictionary<ulong, ThreadSettings> Threads { get; set; } = [];
    public List<Reminder> Reminders { get; set; } = [];
    public List<ReminderDelivery> ReminderDeliveries { get; set; } = [];
    public DailySettings? Daily
    {
        get; set;
    }
    public List<string> Questions { get; set; } = [];
    public int NextQuestion
    {
        get; set;
    }
    public List<Book> Books { get; set; } = [];
    public List<Proposal> Proposals { get; set; } = [];
    public Dictionary<ulong, int> Votes { get; set; } = [];
    public HashSet<ulong> ClubSubscribers { get; set; } = [];
    public Dictionary<ulong, string> ClubNotified { get; set; } = [];
    public Dictionary<ulong, ClubNotification> ClubPending { get; set; } = [];
    public bool HideLiveResults
    {
        get; set;
    }
    public Proposal? CurrentClubBook
    {
        get; set;
    }
    public ClubMeeting? Meeting
    {
        get; set;
    }
    public ClubMeetingPoll? MeetingPoll
    {
        get; set;
    }
    public ulong ClubDiscussionChannel
    {
        get; set;
    }
    public bool VotingOpen
    {
        get; set;
    }
    public ClubPhase? Phase
    {
        get; set;
    }
    public string RoundId { get; set; } = Guid.NewGuid().ToString("N");
    public string RoundName { get; set; } = "Klub książki";
    public DateTimeOffset? VotingDeadline
    {
        get; set;
    }
    public List<ClubResult> ClubHistory { get; set; } = [];
    public List<ClubArchiveEntry> ReadingArchive { get; set; } = [];
    public Dictionary<string, int> ReadingGoals { get; set; } = [];
    public SocialData Social { get; set; } = new();
    public FeaturePolicy Access { get; set; } = new();
    public ServerIntegrations Integrations { get; set; } = new();
    public List<AccessAuditEntry> AccessAudit { get; set; } = [];
    public Dictionary<ulong, DateTimeOffset> PersonalDataCutoffs { get; set; } = new();
    public int NextId { get; set; } = 1;
    // Records are immutable; copy collections and nested mutable history, not every record via JSON.
    public CommunityData Snapshot(bool includeItems = true, bool includeSocial = true, bool includeBingoEntries = true) => new() { EnabledChannels = new(EnabledChannels), Threads = new(Threads), Reminders = includeItems ? new(Reminders) : [], ReminderDeliveries = includeItems ? new(ReminderDeliveries) : [], Daily = Daily, Questions = new(Questions), NextQuestion = NextQuestion, Books = includeItems ? new(Books) : [], Proposals = new(Proposals), Votes = new(Votes), ClubSubscribers = new(ClubSubscribers), ClubNotified = new(ClubNotified), ClubPending = new(ClubPending), HideLiveResults = HideLiveResults, CurrentClubBook = CurrentClubBook, Meeting = Meeting, MeetingPoll = MeetingPoll?.Snapshot(), ClubDiscussionChannel = ClubDiscussionChannel, VotingOpen = VotingOpen, Phase = Phase, RoundId = RoundId, RoundName = RoundName, VotingDeadline = VotingDeadline, ReadingArchive = new(ReadingArchive), ClubHistory = ClubHistory.Select(x => x with { Proposals = new(x.Proposals), Counts = new(x.Counts) }).ToList(), ReadingGoals = new(ReadingGoals), Access = Access.Snapshot(), Integrations = Integrations.Snapshot(), AccessAudit = new(AccessAudit), PersonalDataCutoffs = new(PersonalDataCutoffs), Social = includeSocial ? Social.Snapshot(includeBingoEntries) : new(), NextId = NextId };
}

// A separate versioned JSON file keeps the v0.1 channel configuration intact.
// All reads return detached snapshots, and writes are serialized and atomically replaced.
public sealed class CommunityStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CommunityData _data;
    private readonly PostgresCommunityPersistence? _postgres;
    public CommunityStore(string path, PostgresCommunityPersistence? postgres = null, bool importLegacy = false, string? legacyChannelsPath = null)
    {
        _path = Path.GetFullPath(path);
        _postgres = postgres;
        _data = postgres is not null ? postgres.Load(_path, importLegacy, legacyChannelsPath) : File.Exists(_path)
            ? JsonSerializer.Deserialize<CommunityData>(File.ReadAllText(_path)) ?? throw new InvalidDataException("Invalid community data")
            : new CommunityData();
        _data.Access.MigrateLegacy();
    }
    public AccessAuditEntry[] RecentAccessAudit() => Volatile.Read(ref _data).AccessAudit.TakeLast(25).Reverse().ToArray();
    public Task<bool> ChangeAccessAsync(ulong actor, Action<FeaturePolicy> change, CancellationToken ct = default) => ChangeAsync(d => { var before = d.Access.Snapshot(); change(d.Access); AccessAuditRules.Record(d.AccessAudit, before, d.Access, actor, DateTimeOffset.UtcNow); return true; }, ct);
    public static void RecordAdmin(CommunityData d, ulong actor, string operation, string target)
    {
        d.AccessAudit.Add(new(DateTimeOffset.UtcNow, actor, operation, target, "wykonano"));
        if (d.AccessAudit.Count > AccessAuditRules.Limit)
            d.AccessAudit.RemoveRange(0, d.AccessAudit.Count - AccessAuditRules.Limit);
    }
    public Task<T> ChangeAuditedAsync<T>(ulong actor, string operation, string target, Func<CommunityData, T> change, bool social = false, CancellationToken ct = default)
    {
        T Wrapped(CommunityData d)
        {
            var result = change(d);
            if (result is not false)
                RecordAdmin(d, actor, operation, target);
            return result;
        }
        return social ? ChangeSocialAsync(Wrapped, ct) : ChangeAsync(Wrapped, ct);
    }
    public object ExportOwnData(ulong owner) => PrivacyFeature.SelectOwn(Volatile.Read(ref _data), owner);
    // Published state is never mutated. Projections return immutable records or detached collections,
    // rather than copying all unrelated guild data on scheduler and profile hot paths.
    public ReaderProfile ReadProfile(ulong owner) => SocialRules.Profile(Volatile.Read(ref _data).Social, owner);
    public ReaderProfile ReadPublicProfile(ulong owner) => SocialRules.PublicProfile(Volatile.Read(ref _data).Social, owner);
    public HashSet<ulong> StatsOwners() => Volatile.Read(ref _data).Social.Profiles.Where(p => p.Value.ShareStats).Select(p => p.Key).ToHashSet();
    public bool HasContestWatch() => Volatile.Read(ref _data).Social.ContestWatch is not null;
    public ContestWatch? ReadContestWatch() => Volatile.Read(ref _data).Social.ContestWatch is { } watch ? watch with { Seen = [.. watch.Seen] } : null;
    public bool ContestWatchCurrent(string revision)
    {
        var d = Volatile.Read(ref _data);
        return d.Access.Mode(Feature.LiteraryContests) != AccessMode.Disabled && d.Social.ContestWatch?.Revision == revision;
    }
    public Reminder? FindReminder(ulong owner, int id, bool admin) => Volatile.Read(ref _data).Reminders.FirstOrDefault(r => r.Id == id && (r.Channel == 0 ? r.Owner == owner : admin));
    public bool ExpiredDeliveries(DateTimeOffset now) => Volatile.Read(ref _data).ReminderDeliveries.Any(x => x.Expires <= now);
    public bool VotingExpired(DateTimeOffset now)
    {
        var d = Volatile.Read(ref _data);
        return d.VotingOpen && d.VotingDeadline is { } end && end <= now;
    }
    public Reminder[] DueReminders(DateTimeOffset now, int limit)
    {
        var d = Volatile.Read(ref _data);
        return d.Access.Mode(Feature.Reminders) == AccessMode.Disabled ? [] : d.Reminders.Where(r => !r.Paused && r.Due <= now).OrderBy(r => r.Due).Take(limit).ToArray();
    }
    public bool ReminderCurrent(Reminder reminder)
    {
        var d = Volatile.Read(ref _data);
        return d.Access.Mode(Feature.Reminders) != AccessMode.Disabled && d.Reminders.Any(r => r == reminder && !r.Paused);
    }
    public (DailySettings? Settings, string[] Questions, int Next) DailySchedule()
    {
        var d = Volatile.Read(ref _data);
        return (d.Daily, d.Questions.ToArray(), d.NextQuestion);
    }
    public ClubDeliveryView? ClubDelivery(DateTimeOffset now)
    {
        var d = Volatile.Read(ref _data);
        if (!d.Integrations.Club.ClubDm || d.Access.Mode(Feature.BookClub) == AccessMode.Disabled || !d.VotingOpen || d.Proposals.Count == 0 || (d.VotingDeadline is { } end && end <= now))
            return null;
        return new(d.RoundId, d.RoundName, d.Proposals.ToArray(), d.ClubSubscribers.Any(id => d.ClubNotified.GetValueOrDefault(id) != d.RoundId && (!d.ClubPending.TryGetValue(id, out var job) || job.RoundId != d.RoundId)));
    }
    public ClubNotification[] PendingClub(DateTimeOffset now, int limit)
    {
        var d = Volatile.Read(ref _data);
        return d.ClubPending.Values.Where(j => j.RoundId == d.RoundId && j.Due <= now && d.ClubSubscribers.Contains(j.Owner)).OrderBy(j => j.Due).Take(limit).ToArray();
    }
    public bool ClubJobCurrent(ClubNotification job, DateTimeOffset now)
    {
        var d = Volatile.Read(ref _data);
        return d.Integrations.Club.ClubDm && d.Access.Mode(Feature.BookClub) != AccessMode.Disabled && d.VotingOpen && (d.VotingDeadline is null || d.VotingDeadline > now) && d.RoundId == job.RoundId && d.ClubSubscribers.Contains(job.Owner) && d.ClubPending.GetValueOrDefault(job.Owner) == job;
    }
    public OperatorGuildCounts OperatorCounts()
    {
        var d = Volatile.Read(ref _data);
        var now = DateTimeOffset.UtcNow;
        return new(d.Reminders.Count, d.Reminders.Count(r => r.Paused), d.Reminders.Count(r => !r.Paused && r.Due <= now), d.ClubPending.Count, d.Social.Profiles.Count, d.Social.Buddies.Count, d.Social.Boards.Count, d.Social.Challenges.Count, d.Daily is not null, Enum.GetValues<Feature>().Count(f => d.Access.Mode(f) == AccessMode.Disabled), d.AccessAudit.Count);
    }
    public ServerIntegrations ReadIntegrations() => Volatile.Read(ref _data).Integrations.Snapshot();
    public FeaturePolicy ReadAccess() => Volatile.Read(ref _data).Access.Snapshot();
    public bool ChannelEnabled(ulong id) => Volatile.Read(ref _data).EnabledChannels.Contains(id);
    public ulong[] EnabledChannels() => Volatile.Read(ref _data).EnabledChannels.Order().ToArray();
    public Task<CommunityBackup> ExportAsync(ulong guildId, ChannelStore channels, CancellationToken ct = default) => _postgres is not null ? _postgres.ExportAsync(ct) : Task.FromResult(new CommunityBackup(2, guildId, DateTimeOffset.UtcNow, Read(d => d, includeSocial: true), channels.List(), null));
    public bool Probe() => _postgres?.Probe() ?? true;
    public Task<bool> ProbeAsync(CancellationToken ct = default) => _postgres?.ProbeAsync(ct) ?? Task.FromResult(true);
    public T Read<T>(Func<CommunityData, T> read, bool includeSocial = false) => read(Volatile.Read(ref _data).Snapshot(includeSocial: includeSocial));
    public T ReadSocial<T>(Func<CommunityData, T> read) => read(Volatile.Read(ref _data).Snapshot(includeItems: false, includeBingoEntries: false));
    public (BingoBoard Board, BingoEntry[] Entries) ReadBingo(int board, ulong owner)
    {
        var social = Volatile.Read(ref _data).Social;
        var b = SocialRules.Board(social, board);
        return (b with
        {
            Categories = [.. b.Categories]
        }, social.BingoEntries.Where(e => e.Board == board && e.Owner == owner).ToArray());
    }
    public T Change<T>(Func<CommunityData, T> change) => ChangeAsync(change).GetAwaiter().GetResult();
    public Task<T> ChangeAsync<T>(Func<CommunityData, T> change, CancellationToken ct = default) => ChangeCoreAsync(change, false, ct);
    public Task<T> ChangeSocialAsync<T>(Func<CommunityData, T> change, CancellationToken ct = default) => ChangeCoreAsync(change, true, ct);
    public bool AllowsPersonalInteraction(ulong owner, ulong? originSnowflake)
    {
        var snapshot = Volatile.Read(ref _data);
        return !snapshot.PersonalDataCutoffs.TryGetValue(owner, out var cutoff) || PersonalOperationGate.IsAfterCutoff(originSnowflake, cutoff);
    }
    public DateTimeOffset PersonalCutoff(ulong owner) => Volatile.Read(ref _data).PersonalDataCutoffs.GetValueOrDefault(owner);
    public Task<int> ErasePersonalDataAsync(ulong owner, PersonalDataCategories categories, CancellationToken ct = default, DateTimeOffset? cutoff = null)
    {
        PersonalDataRules.Validate(owner, categories);
        return ChangeCoreAsync(d =>
        {
            var removed = PersonalDataRules.Erase(d, owner, categories);
            d.PersonalDataCutoffs[owner] = cutoff ?? DateTimeOffset.UtcNow;
            return removed;
        }, true, ct, categories.HasFlag(PersonalDataCategories.Library) ? owner : null);
    }
    private async Task<T> ChangeCoreAsync<T>(Func<CommunityData, T> change, bool social, CancellationToken ct, ulong? eraseLibraryOwner = null)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var next = _data.Snapshot(includeSocial: social);
            var result = change(next);
            // Published collections must not be mutable through callback results.
            var published = next.Snapshot(includeSocial: social);
            if (!social)
                published.Social = _data.Social;
            if (_postgres is not null)
            {
                await _postgres.SaveAsync(_data, published, ct, eraseLibraryOwner);
                Volatile.Write(ref _data, published);
                return result;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(published), ct);
                File.Move(temp, _path, true);
                Volatile.Write(ref _data, published);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return result;
        }
        finally { _gate.Release(); }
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
        if (value.Length == 0)
            value = "Dyskusja";
        return value.Length > 100 ? value[..(char.IsHighSurrogate(value[99]) ? 99 : 100)] : value;
    }
    public static bool TryTime(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    public static bool TryDate(string text, out DateTimeOffset date) =>
        DateTimeOffset.TryParseExact(text, "yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    public static bool DailyDue(DailySettings daily, DateTimeOffset local) =>
        TryTime(daily.Time, out var time) && TimeOnly.FromDateTime(local.DateTime) >= time &&
        daily.LastDate != local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    // The automatic worker and operator publish from the same transactional cursor.
    // The revision also distinguishes consecutive manual publications of a one-item pool.
    public static string? ReserveDailyQuestion(CommunityData data, DailySettings expected, IReadOnlyList<string> expectedQuestions, int expectedNext, DateTimeOffset local, bool manual)
    {
        if (data.Daily != expected || data.NextQuestion != expectedNext ||
            data.Questions.Count == 0 || !data.Questions.SequenceEqual(expectedQuestions, StringComparer.Ordinal) ||
            !manual && !DailyDue(expected, local))
        {
            return null;
        }

        var index = expectedNext % data.Questions.Count;
        var question = data.Questions[index];
        data.NextQuestion = index + 1;
        data.Daily = expected with
        {
            LastDate = local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            PublicationRevision = checked(expected.PublicationRevision + 1)
        };
        return question;
    }

    public static int AddReminder(CommunityData d, ulong owner, ulong channel, DateTimeOffset due, string text, int repeatMinutes = 0, string? readingSessionId = null)
    {
        if (d.Reminders.Count(x => x.Owner == owner) >= 20)
            throw new InvalidOperationException("Limit 20 aktywnych przypomnień.");
        var id = d.NextId++;
        var local = TimeZoneInfo.ConvertTime(due, ReminderZone);
        d.Reminders.Add(new Reminder(id, owner, channel, due, text, RepeatMinutes: repeatMinutes, Scheduled: due, RepeatLocalTime: repeatMinutes != 0 ? local.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : null, RepeatDay: local.Day, ReadingSessionId: readingSessionId));
        return id;
    }
    // Atomically consume one due occurrence and create its DM action if applicable.
    public static ReminderReservation? ReserveReminder(CommunityData data, Reminder expected, DateTimeOffset now, string? sessionId)
    {
        if (data.Access.Mode(Feature.Reminders) == AccessMode.Disabled || expected.Paused || expected.Due > now)
            return null;

        var index = data.Reminders.FindIndex(reminder => reminder == expected);
        if (index < 0)
            return null;

        var next = NextReminder(expected, now);
        if (next is null)
            data.Reminders.RemoveAt(index);
        else
            data.Reminders[index] = next;

        if (expected.Channel != 0)
            return new ReminderReservation(0);

        var deliveryId = data.NextId++;
        data.ReminderDeliveries.Add(new ReminderDelivery(deliveryId, expected.Owner, expected.Text, now.AddDays(7), sessionId));
        return new ReminderReservation(deliveryId);
    }

    public static bool CancelReminder(CommunityData d, int id, ulong owner, bool admin) =>
        d.Reminders.RemoveAll(x => x.Id == id && (x.Channel == 0 ? x.Owner == owner : admin)) > 0;
    public static bool Vote(CommunityData d, ulong user, int proposal)
    {
        if (!d.VotingOpen || (d.VotingDeadline is { } deadline && deadline <= DateTimeOffset.UtcNow) || !d.Proposals.Any(x => x.Id == proposal))
            return false;
        d.Votes[user] = proposal;
        return true;
    }
    public static (int Count, long Pages) Stats(CommunityData d, ulong owner, int year)
    {
        var books = d.Books.Where(x => x.Owner == owner && x.Status == "przeczytana" && x.Finished.Year == year).ToArray();
        return (books.Length, books.Sum(x => (long)x.Pages));
    }

    public static DateTimeOffset RequireFutureDate(string text, TimeZoneInfo zone)
    {
        if (!TryLocalDate(text, zone, out var due) || due <= DateTimeOffset.UtcNow || due > DateTimeOffset.UtcNow.AddYears(1))
            throw new ArgumentException("Podaj przyszłą datę w ciągu roku: RRRR-MM-DD GG:mm (czas polski). Przy zmianie czasu podaj offset +01:00/+02:00.");
        return due;
    }

    public static bool TryLocalDate(string text, TimeZoneInfo zone, out DateTimeOffset result)
    {
        if (TryDate(text, out result))
            return true;
        if (!DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ||
            zone.IsInvalidTime(time) || zone.IsAmbiguousTime(time))
            return false;
        result = new DateTimeOffset(time, zone.GetUtcOffset(time));
        return true;
    }
    private static readonly TimeZoneInfo ReminderZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
    public static int RepeatInterval(string value) => value.Trim().ToLowerInvariant() switch
    {
        "" or "raz" => 0,
        "codziennie" => 1440,
        "cotygodniowo" => 10080,
        "comiesiecznie" or "comiesięcznie" => -1,
        _ => throw new ArgumentException("Powtarzanie: raz, codziennie, cotygodniowo lub comiesięcznie.")
    };
    public static string RepeatLabel(int interval) => interval switch { 0 => "Jednorazowo", 1440 => "Codziennie", 10080 => "Co tydzień", -1 => "Co miesiąc", _ => $"Co {interval} min" };
    private static DateTimeOffset ResolveLocal(DateTime local, TimeSpan preferredOffset)
    {
        while (ReminderZone.IsInvalidTime(local))
            local = local.AddMinutes(1);
        var offset = ReminderZone.GetUtcOffset(local);
        if (ReminderZone.IsAmbiguousTime(local))
        {
            var offsets = ReminderZone.GetAmbiguousTimeOffsets(local);
            offset = offsets.Contains(preferredOffset) ? preferredOffset : offsets.Max();
        }
        return new DateTimeOffset(local, offset);
    }
    public static Reminder? NextReminder(Reminder reminder, DateTimeOffset now)
    {
        if (reminder.RepeatMinutes == 0)
            return null;
        var anchor = TimeZoneInfo.ConvertTime(reminder.Scheduled ?? reminder.Due, ReminderZone);
        var localNow = TimeZoneInfo.ConvertTime(now, ReminderZone);
        var time = TimeOnly.TryParseExact(reminder.RepeatLocalTime, "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : TimeOnly.FromDateTime(anchor.DateTime);
        var day = reminder.RepeatDay > 0 ? reminder.RepeatDay : anchor.Day;
        DateTime candidate;
        if (reminder.RepeatMinutes == -1)
        {
            var months = Math.Max(1, (localNow.Year - anchor.Year) * 12 + localNow.Month - anchor.Month);
            var month = new DateTime(anchor.Year, anchor.Month, 1).AddMonths(months);
            candidate = new DateTime(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month))).Add(time.ToTimeSpan());
            if (ResolveLocal(candidate, anchor.Offset) <= now)
            {
                month = month.AddMonths(1);
                candidate = new DateTime(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month))).Add(time.ToTimeSpan());
            }
        }
        else
        {
            int interval = reminder.RepeatMinutes / 1440;
            if (interval <= 0)
                return null;
            var count = Math.Max(1, (localNow.Date - anchor.Date).Days / interval);
            candidate = anchor.Date.AddDays(count * interval).Add(time.ToTimeSpan());
            if (ResolveLocal(candidate, anchor.Offset) <= now)
                candidate = candidate.AddDays(interval);
        }
        var next = ResolveLocal(candidate, anchor.Offset);
        return reminder with
        {
            Due = next,
            Scheduled = next,
            Attempts = 0,
            RepeatLocalTime = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            RepeatDay = day
        };
    }
    public static Reminder Reschedule(Reminder reminder, DateTimeOffset due)
    {
        var local = TimeZoneInfo.ConvertTime(due, ReminderZone);
        return reminder with
        {
            Due = due,
            Scheduled = due,
            Attempts = 0,
            RepeatLocalTime = reminder.RepeatMinutes != 0 ? local.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : null,
            RepeatDay = local.Day
        };
    }
    public static string BookStatus(string text) => text.Trim().ToLowerInvariant() switch
    {
        "tbr" or "planowana" => "planowana",
        "czytam" or "czytana" => "czytana",
        "przeczytana" => "przeczytana",
        "porzucona" => "porzucona",
        _ => throw new ArgumentException("Status: planowana, czytana, przeczytana lub porzucona.")
    };
    public static string GoalKey(ulong user, int year) => $"{user}:{year}";
    public static bool CloseVoting(CommunityData d, DateTimeOffset now)
    {
        if (!d.VotingOpen)
            return false;
        d.VotingOpen = false;
        d.VotingDeadline = null;
        d.Phase = ClubPhase.Results;
        d.ClubPending.Clear();
        d.ClubHistory.Add(new ClubResult(d.RoundName, now, d.Proposals.ToList(),
            d.Proposals.ToDictionary(p => p.Id, p => d.Votes.Values.Count(v => v == p.Id))));
        return true;
    }
}
