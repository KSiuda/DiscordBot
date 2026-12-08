using System.Globalization;
using OazaBot.Features.Challenges;
using OazaBot.Features.ReaderProfiles;
using OazaBot.Features.ReadingEvents;
using OazaBot.Features.NextRead;
namespace OazaBot.Infrastructure;

public sealed record ReaderProfile(bool ShareProfile = false, bool ShareLibrary = false, bool ShareStats = false, string Bio = "", string Interests = "", string Favorites = "", bool ListInDirectory = false, bool ShareCommonReadings = false, bool ShareReadingTrends = false);
public sealed record BuddyGroup(int Id, ulong Owner, string Title, string Author, ulong Channel, ulong Thread = 0, bool Closed = false);
public sealed record BuddyMember(int Group, ulong User, int Progress = 0);
public sealed record BingoBoard(int Id, string Name, string[] Categories, DateOnly Start, DateOnly End, bool Closed = false, string? Theme = null);
public sealed record BingoEntry(int Board, ulong Owner, int Cell, int BookId, string Title, string Author, string? Cover);
public sealed record ReadingChallenge(int Id, ulong Owner, string Name, bool Group, bool Pages, int Target, DateOnly Start, DateOnly End, bool Closed = false, ChallengeMetric? Metric = null, DateOnly? ClosedOn = null);
public sealed record ChallengeMember(int Challenge, ulong User);
public sealed record ContestWatch(ulong Channel, string Filter, string[] Seen, string Revision);
public sealed record ReadingTotals(int Readers, long Books, long Pages);
public sealed class SocialData
{
    public List<JournalPublication> JournalPublications { get; set; } = [];
    public List<NextReadPoll> NextReadPolls { get; set; } = [];
    public ContestWatch? ContestWatch
    {
        get; set;
    }
    public Dictionary<ulong, ReaderProfile> Profiles { get; set; } = [];
    public List<BuddyGroup> Buddies { get; set; } = [];
    public List<BuddyMember> BuddyMembers { get; set; } = [];
    public List<BingoBoard> Boards { get; set; } = [];
    public List<BingoEntry> BingoEntries { get; set; } = [];
    public List<ReadingChallenge> Challenges { get; set; } = [];
    public List<ChallengeMember> ChallengeMembers { get; set; } = [];
    public SocialData Snapshot(bool includeEntries = true) => new() { JournalPublications = new(JournalPublications), NextReadPolls = NextReadPolls.Select(x => x.Snapshot()).ToList(), ContestWatch = ContestWatch is { } watch ? watch with { Seen = [.. watch.Seen] } : null, Profiles = new(Profiles), Buddies = new(Buddies), BuddyMembers = new(BuddyMembers), Boards = Boards.Select(x => x with { Categories = [.. x.Categories] }).ToList(), BingoEntries = includeEntries ? new(BingoEntries) : [], Challenges = new(Challenges), ChallengeMembers = new(ChallengeMembers) };
}
public static class SocialRules
{
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
    public static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Warsaw).DateTime);
    public static DateOnly Date(Book b) => DateOnly.FromDateTime(b.Finished.DateTime);
    public static bool FinishedIn(Book b, DateOnly start, DateOnly end) => b.Status == "przeczytana" && b.Finished != DateTimeOffset.MinValue && Date(b) >= start && Date(b) <= end;
    public static ReadingTotals Totals(IEnumerable<Book> books, HashSet<ulong> owners, DateOnly start, DateOnly end)
    {
        var selected = books.Where(b => owners.Contains(b.Owner) && FinishedIn(b, start, end)).ToArray();
        return new(selected.Select(b => b.Owner).Distinct().Count(), selected.LongLength, selected.Sum(b => (long)b.Pages));
    }
    public static ReaderProfile Profile(SocialData d, ulong owner) => d.Profiles.GetValueOrDefault(owner) ?? new();
    public static ReaderProfile PublicProfile(SocialData d, ulong owner)
    {
        var p = Profile(d, owner);
        if (!p.ShareProfile)
            throw new ArgumentException("Ten profil jest prywatny.");
        return p;
    }
    public static void SetProfile(SocialData d, ulong owner, ReaderProfile profile)
    {
        if (profile.Bio.Length > 300)
            throw new ArgumentException("Opis: maksymalnie 300 znaków.");
        profile = profile with
        {
            Interests = ReaderCardRules.CleanInterests(profile.Interests),
            Favorites = ReaderCardRules.CleanFavorites(profile.Favorites)
        };
        if (!profile.ShareProfile)
            profile = profile with
            {
                ShareLibrary = false,
                ListInDirectory = false
            };
        if (!profile.ShareLibrary)
            profile = profile with
            {
                ShareCommonReadings = false
            };
        if (!profile.ShareStats)
            profile = profile with
            {
                ShareReadingTrends = false
            };
        if (!d.Profiles.ContainsKey(owner) && d.Profiles.Count >= 10000)
            throw new ArgumentException("Limit profili serwera.");
        d.Profiles[owner] = profile;
    }
    public static int CreateBuddy(CommunityData d, ulong owner, Book book, ulong channel)
    {
        if (book.Owner != owner || channel == 0)
            throw new ArgumentException("Nieprawidłowa książka lub kanał.");
        var s = d.Social;
        if (s.Buddies.Count >= 500 || s.Buddies.Count(x => x.Owner == owner && !x.Closed) >= 5)
            throw new ArgumentException("Limit wspólnych lektur.");
        if (s.Buddies.Any(x => !x.Closed && BookIdentity.Normalize(x.Title) == BookIdentity.Normalize(book.Title) && BookIdentity.Normalize(x.Author) == BookIdentity.Normalize(book.Author)))
            throw new ArgumentException("Ta wspólna lektura już istnieje.");
        var id = d.NextId++;
        s.Buddies.Add(new(id, owner, book.Title, book.Author, channel));
        s.BuddyMembers.Add(new(id, owner));
        return id;
    }
    public static BuddyGroup Buddy(SocialData d, int id) => d.Buddies.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Lektura nie istnieje.");
    public static void JoinBuddy(SocialData d, int id, ulong owner)
    {
        var b = Buddy(d, id);
        if (b.Closed)
            throw new ArgumentException("Lektura zakończona.");
        if (d.BuddyMembers.Any(x => x.Group == id && x.User == owner))
            return;
        if (d.BuddyMembers.Count >= 25000 || d.BuddyMembers.Count(x => x.Group == id) >= 100 || d.BuddyMembers.Count(x => x.User == owner) >= 50)
            throw new ArgumentException("Limit uczestnictwa.");
        d.BuddyMembers.Add(new(id, owner));
    }
    public static void SetProgress(SocialData d, int id, ulong owner, int percent)
    {
        if (Buddy(d, id).Closed || percent is < 0 or > 100)
            throw new ArgumentException("Nieprawidłowy postęp.");
        int i = d.BuddyMembers.FindIndex(x => x.Group == id && x.User == owner);
        if (i < 0)
            throw new ArgumentException("Najpierw dołącz.");
        d.BuddyMembers[i] = d.BuddyMembers[i] with
        {
            Progress = percent
        };
    }
    public static int CreateBoard(CommunityData d, string name, string categories, DateOnly start, DateOnly end)
    {
        var cells = categories.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (cells.Length is not (9 or 25) || cells.Any(c => c.Length > 80) || cells.Distinct(StringComparer.OrdinalIgnoreCase).Count() != cells.Length)
            throw new ArgumentException("Podaj 9 lub 25 różnych kategorii, po jednej w wierszu (maks. 80 znaków).");
        if (end < start || end > start.AddYears(1) || d.Social.Boards.Count >= 100)
            throw new ArgumentException("Nieprawidłowy okres lub limit plansz.");
        int id = d.NextId++;
        d.Social.Boards.Add(new(id, name, cells, start, end));
        return id;
    }
    public static BingoBoard Board(SocialData d, int id) => d.Boards.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Plansza nie istnieje.");
    public static void Assign(SocialData d, int board, ulong owner, int cell, Book book, DateOnly today)
    {
        var b = Board(d, board);
        if (b.Closed || today < b.Start || today > b.End || cell < 0 || cell >= b.Categories.Length || book.Owner != owner || !FinishedIn(book, b.Start, today < b.End ? today : b.End))
            throw new ArgumentException("Wybierz książkę ukończoną w okresie tej planszy.");
        if (d.BingoEntries.Any(e => e.Board == board && e.Owner == owner && e.Cell != cell && (e.BookId == book.Id || BookIdentity.Normalize(e.Title) == BookIdentity.Normalize(book.Title) && BookIdentity.Normalize(e.Author) == BookIdentity.Normalize(book.Author))))
            throw new ArgumentException("Jedna książka może zająć tylko jedno pole.");
        if (d.BingoEntries.Count >= 100000 && !d.BingoEntries.Any(e => e.Board == board && e.Owner == owner && e.Cell == cell))
            throw new ArgumentException("Limit wpisów bingo.");
        d.BingoEntries.RemoveAll(e => e.Board == board && e.Owner == owner && e.Cell == cell);
        d.BingoEntries.Add(new(board, owner, cell, book.Id, book.Title, book.Author, CatalogJson.SafeCover(book.CoverUrl)));
    }
    public static int Lines(BingoBoard b, IEnumerable<BingoEntry> entries)
    {
        var n = b.Categories.Length == 9 ? 3 : 5;
        var cells = entries.Select(e => e.Cell).ToHashSet();
        int count = 0;
        for (int i = 0; i < n; i++)
        {
            if (Enumerable.Range(0, n).All(j => cells.Contains(i * n + j)))
                count++;
            if (Enumerable.Range(0, n).All(j => cells.Contains(j * n + i)))
                count++;
        }
        if (Enumerable.Range(0, n).All(i => cells.Contains(i * n + i)))
            count++;
        if (Enumerable.Range(0, n).All(i => cells.Contains(i * n + n - i - 1)))
            count++;
        return count;
    }
    public static int CreateChallenge(CommunityData d, ulong owner, string name, bool group, bool pages, int target, DateOnly start, DateOnly end)
    {
        if (target < 1 || target > (pages ? 1000000 : 10000) || end < start || end > start.AddYears(1) || d.Social.Challenges.Count >= 500 || d.Social.Challenges.Count(x => x.Owner == owner && !x.Closed) >= 10)
            throw new ArgumentException("Nieprawidłowy cel, okres lub limit wyzwań.");
        int id = d.NextId++;
        d.Social.Challenges.Add(new(id, owner, name, group, pages, target, start, end));
        d.Social.ChallengeMembers.Add(new(id, owner));
        return id;
    }
    public static ReadingChallenge Challenge(SocialData d, int id, ulong user) => d.Challenges.FirstOrDefault(x => x.Id == id && (x.Group || x.Owner == user)) ?? throw new ArgumentException("Wyzwanie niedostępne.");
    public static void JoinChallenge(SocialData d, int id, ulong owner, DateOnly today)
    {
        var c = Challenge(d, id, owner);
        if (!c.Group || c.Closed || today > c.End)
            throw new ArgumentException("Wyzwanie zamknięte.");
        if (d.ChallengeMembers.Any(x => x.Challenge == id && x.User == owner))
            return;
        if (d.ChallengeMembers.Count >= 25000 || d.ChallengeMembers.Count(x => x.Challenge == id) >= 2500 || d.ChallengeMembers.Count(x => x.User == owner) >= 50)
            throw new ArgumentException("Limit uczestnictwa.");
        d.ChallengeMembers.Add(new(id, owner));
    }
    public static void Erase(SocialData d, ulong owner) => PersonalDataRules.EraseSocial(d, owner, PersonalDataCategories.Profile | PersonalDataCategories.Bingo | PersonalDataCategories.Buddy | PersonalDataCategories.Challenges);
}
