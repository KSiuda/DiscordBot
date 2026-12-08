using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OazaBot.Features.Challenges;
using OazaBot.Infrastructure;

namespace OazaBot.Features.ReadingEvents;

public sealed record ReadingSession(string Id, ulong AnnouncementChannel, ulong ChatChannel, string Title, DateTimeOffset Start, bool Cancelled = false);
public sealed record JournalPublication(ulong Owner, ulong Channel, string Key, string Token, DateTimeOffset Created, ulong MessageId = 0);
public sealed record ReadingChronicle(int Sessions, int Boards, int Challenges, int ClubReadings);
public static class ReadingEventRules
{
    public const int SessionLimit = 200, JournalLimit = 5000;
    public static bool SessionMapped(ServerIntegrations s, ReadingSession r) => s.Club.ReadingSessions &&
        r.AnnouncementChannel != 0 && r.ChatChannel != 0 && s.Get(IntegrationSlot.ReadingSessionAnnouncements) == r.AnnouncementChannel && s.Get(IntegrationSlot.ReadingSessionChat) == r.ChatChannel;
    public static ReadingSession CreateSession(ServerIntegrations s, string title, DateTimeOffset start, DateTimeOffset now)
    {
        title = title.Trim();
        var a = s.Get(IntegrationSlot.ReadingSessionAnnouncements);
        var c = s.Get(IntegrationSlot.ReadingSessionChat);
        if (!s.Club.ReadingSessions || a == 0 || c == 0 || title.Length is < 1 or > 180 || title.Any(char.IsControl) || start <= now || start > now.AddYears(1))
            throw new ArgumentException("Nieprawidłowa lektura, termin lub konfiguracja Czytanek.");
        if (s.ReadingSessions.Count >= SessionLimit)
            throw new ArgumentException("Limit sesji. Usuń niepotrzebne sesje.");
        var r = new ReadingSession(Guid.NewGuid().ToString("N"), a, c, title, start);
        s.ReadingSessions.Add(r);
        return r;
    }
    public static ReadingSession Session(ServerIntegrations s, string id) => s.ReadingSessions.SingleOrDefault(x => x.Id == id) ?? throw new ArgumentException("Czytanka niedostępna.");
    public static string ReminderText(ReadingSession r) => "Czytanka: " + r.Title + " • " + r.Start.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture) + " [Czytanka " + r.Id + "]";
    public static DateTimeOffset ReminderDue(ReadingSession r, DateTimeOffset now)
    {
        if (r.Cancelled || r.Start.AddHours(-1) <= now)
            throw new ArgumentException("Za późno na przypomnienie godzinę przed spotkaniem.");
        return r.Start.AddHours(-1);
    }
    public static void CancelSession(CommunityData d, string id, bool remove)
    {
        var r = Session(d.Integrations, id);
        d.Reminders.RemoveAll(x => x.Channel == 0 && ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id);
        d.ReminderDeliveries.RemoveAll(x => ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id);
        if (remove)
            d.Integrations.ReadingSessions.Remove(r);
        else
            d.Integrations.ReadingSessions[d.Integrations.ReadingSessions.IndexOf(r)] = r with
            {
                Cancelled = true
            };
    }
    public static string JournalKey(string kind, int id) => kind + ":" + id.ToString(CultureInfo.InvariantCulture);
    public static string Fingerprint(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)))[..24];
    public static string BookEntry(Book book, ulong owner, DateOnly today)
    {
        if (book.Owner != owner || book.Status != "przeczytana" || book.Finished == DateTimeOffset.MinValue || SocialRules.Date(book) > today)
            throw new ArgumentException("Wybierz własną ukończoną książkę z datą ukończenia.");
        return "Ukończona lektura: " + BookIdentity.Clip(book.Title, 180) + " — " + BookIdentity.Clip(book.Author, 120);
    }
    public static string ChallengeEntry(ReadingChallenge c, ulong owner, long progress)
    {
        if (c.Group || c.Owner != owner || progress < c.Target)
            throw new ArgumentException("Wybierz własne osiągnięte wyzwanie osobiste.");
        return "Osiągnięcie: " + BookIdentity.Clip(c.Name, 100) + " • cel " + c.Target + " " + ChallengeV2Rules.Unit(c);
    }
    public static JournalPublication ReserveJournal(CommunityData d, ulong owner, ulong channel, string key, DateTimeOffset now)
    {
        if (owner == 0 || channel == 0 || !d.Integrations.Club.JournalSharing || d.Integrations.Get(IntegrationSlot.BookJournal) != channel)
            throw new ArgumentException("Dziennik jest niedostępny.");
        if (d.Social.JournalPublications.Any(x => x.Owner == owner && x.Key == key))
            throw new ArgumentException("Ten wpis został już wysłany lub wymaga ręcznego sprawdzenia kanału.");
        if (d.Social.JournalPublications.Count >= JournalLimit || d.Social.JournalPublications.Count(x => x.Owner == owner) >= 200)
            throw new ArgumentException("Limit zapisów publikacji dziennika.");
        var p = new JournalPublication(owner, channel, key, Guid.NewGuid().ToString("N"), now);
        d.Social.JournalPublications.Add(p);
        return p;
    }
    public static bool CompleteJournal(SocialData d, JournalPublication p, ulong messageId)
    {
        var k = d.JournalPublications.IndexOf(p);
        if (k < 0 || messageId == 0)
            return false;
        d.JournalPublications[k] = p with
        {
            MessageId = messageId
        };
        return true;
    }
    public static ReadingChronicle Chronicle(CommunityData d, DateOnly start, DateOnly end, DateOnly today, bool sessions, bool bingo, bool challenges, bool club)
    {
        bool In(DateOnly day) => day >= start && day <= end && day <= today;
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        return new(sessions ? d.Integrations.ReadingSessions.Count(x => !x.Cancelled && SessionMapped(d.Integrations, x) && In(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(x.Start, zone).DateTime))) : 0,
            bingo ? d.Social.Boards.Count(x => x.End < today && In(x.End)) : 0,
            challenges ? d.Social.Challenges.Count(x => x.Group && (x.Closed || x.End < today) && In(x.ClosedOn ?? x.End)) : 0,
            club ? d.ReadingArchive.Count(x => x.Month.Year == start.Year && x.Month.Month == start.Month) : 0);
    }
}
