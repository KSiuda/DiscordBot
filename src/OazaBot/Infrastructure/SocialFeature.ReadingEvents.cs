using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Discord;
using Discord.WebSocket;
using OazaBot.Features.Challenges;

namespace OazaBot.Infrastructure;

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

public sealed partial class SocialFeature
{
    private bool SessionAccess(SocketGuildUser u, ServerIntegrations s, ReadingSession r)
        => ReadingEventRules.SessionMapped(s, r) && PlaceVisible(u, IntegrationSlot.ReadingSessionAnnouncements, r.AnnouncementChannel) && PlaceVisible(u, IntegrationSlot.ReadingSessionChat, r.ChatChannel);
    private bool SessionChannels(SocketGuildUser u, ServerIntegrations s)
        => s.Club.ReadingSessions && PlaceVisible(u, IntegrationSlot.ReadingSessionAnnouncements, s.Get(IntegrationSlot.ReadingSessionAnnouncements)) && PlaceVisible(u, IntegrationSlot.ReadingSessionChat, s.Get(IntegrationSlot.ReadingSessionChat));
    private async Task ReadingEventHome(SocketInteraction i, SocketGuildUser u)
    {
        var d = store.Read(x => x);
        var b = Back(u);
        if (SessionChannels(u, d.Integrations))
            b.WithButton("Czytanki", Id(u, "sessions.0"), row: 0);
        if (FeatureDependencies.Journal(d.Access, d.Integrations, ((IGuildUser)u).RoleIds, Admin(u), (slot, id) => FeatureDependencies.Visible(u, slot, id)))
            b.WithButton("Dziennik czytelniczy", Id(u, "journal"), row: 0);
        if (FeatureDependencies.Chronicle(d.Access, d.Integrations, ((IGuildUser)u).RoleIds, Admin(u), (slot, id) => FeatureDependencies.Visible(u, slot, id)))
            b.WithButton("Kronika Oazy", Id(u, "chronicle.month"), row: 1);
        await Show(i, "📚 Wydarzenia czytelnicze", "Harmonogram wspólnych lektur, dobrowolne wpisy do dziennika i podsumowania Oazy. Dostęp zależy od konfiguracji i uprawnień.", b);
    }
    private async Task ReadingSessions(SocketInteraction i, SocketGuildUser u, int page)
    {
        var s = store.ReadIntegrations();
        var b = Back(u, "events");
        if (!SessionChannels(u, s))
        {
            await Show(i, "📖 Czytanki", "Brak dostępu do skonfigurowanych kanałów lub funkcja wyłączona.", b);
            return;
        }
        var rows = s.ReadingSessions.Where(x => SessionAccess(u, s, x) && (Admin(u) || !x.Cancelled && x.Start > DateTimeOffset.UtcNow)).OrderBy(x => x.Start).ToArray();
        page = Page(b, u, "sessions", page, rows.Length, 15);
        Select(b, u, "sessionopen", "Wybierz termin", rows.Skip(page * 15).Take(15).Select(x => (x.Title, x.Id, (string?)(x.Cancelled ? "Odwołana" : x.Start.ToString("dd.MM.yyyy HH:mm zzz")))));
        if (Admin(u))
            b.WithButton("Dodaj termin", Id(u, "sessioncreate"), ButtonStyle.Success, row: 1);
        await Show(i, "📖 Czytanki", $"Terminy w istniejących kanałach. Dostępne wpisy: {rows.Length}.\n[Ogłoszenia](https://discord.com/channels/{u.Guild.Id}/{s.Get(IntegrationSlot.ReadingSessionAnnouncements)}) • [Rozmowy](https://discord.com/channels/{u.Guild.Id}/{s.Get(IntegrationSlot.ReadingSessionChat)})\nPrzypomnienia są osobiste i dobrowolne.", b);
    }
    private async Task OpenSessionForm(SocketMessageComponent i, SocketGuildUser u)
    {
        RequireAdmin(u);
        if (!SessionChannels(u, store.ReadIntegrations()))
            throw new ArgumentException("Najpierw skonfiguruj kanały Czytanek.");
        await i.RespondWithModalAsync(Modal(u, "sessioncreate", "Nowa Czytanka")
            .AddTextInput("Lektura lub temat", "title", maxLength: 180)
            .AddTextInput("Termin: RRRR-MM-DD GG:MM +HH:MM", "start", placeholder: "2027-01-15 19:00 +01:00", maxLength: 23).Build());
    }
    private async Task SaveSession(SocketInteraction i, SocketGuildUser u, string title, string raw)
    {
        RequireAdmin(u);
        if (!DateTimeOffset.TryParseExact(raw, "yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            throw new ArgumentException("Podaj termin wraz z przesunięciem UTC, np. +01:00.");
        var id = await store.ChangeAuditedAsync(u.Id, "Dodano Czytankę", "harmonogram", d =>
        {
            if (!SessionChannels(u, d.Integrations))
                throw new ArgumentException("Kanały są niedostępne.");
            return ReadingEventRules.CreateSession(d.Integrations, title, start, DateTimeOffset.UtcNow).Id;
        });
        await SessionDetail(i, u, id);
    }
    private async Task SessionDetail(SocketInteraction i, SocketGuildUser u, string id)
    {
        var s = store.ReadIntegrations();
        var r = ReadingEventRules.Session(s, id);
        if (!SessionAccess(u, s, r))
            throw new ArgumentException("Termin niedostępny.");
        var b = Back(u, "sessions.0");
        var reminder = store.Read(d => d.Reminders.Any(x => x.Owner == u.Id && x.Channel == 0 && ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id));
        if (reminder || !r.Cancelled && r.Start.AddHours(-1) > DateTimeOffset.UtcNow && Can(u, store.ReadAccess(), Feature.Reminders))
            b.WithButton(reminder ? "Anuluj moje przypomnienie" : "Przypomnij mi godzinę wcześniej", Id(u, (reminder ? "sessionunrem." : "sessionrem.") + id), row: 0);
        if (Admin(u))
        {
            if (!r.Cancelled && r.Start > DateTimeOffset.UtcNow)
                b.WithButton("Odwołaj", Id(u, "sessionconfirm.cancel." + id), ButtonStyle.Danger, row: 1);
            b.WithButton("Usuń z harmonogramu", Id(u, "sessionconfirm.delete." + id), ButtonStyle.Danger, row: 1);
        }
        await Show(i, "📖 " + Safe(r.Title), (r.Cancelled ? "**Odwołana**\n" : "") + $"Termin: <t:{r.Start.ToUnixTimeSeconds()}:F>\n[Rozmowy Czytanek](https://discord.com/channels/{u.Guild.Id}/{r.ChatChannel})\n" + (reminder ? "Przypomnienie ustawione." : "Nie masz przypomnienia."), b);
    }
    private async Task SessionReminder(SocketInteraction i, SocketGuildUser u, string id, bool remove)
    {
        await store.ChangeAsync(d =>
        {
            var r = ReadingEventRules.Session(d.Integrations, id);
            if (!SessionAccess(u, d.Integrations, r))
                throw new ArgumentException("Termin niedostępny.");
            var text = ReadingEventRules.ReminderText(r);
            if (remove)
            {
                d.Reminders.RemoveAll(x => x.Owner == u.Id && x.Channel == 0 && ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id);
                d.ReminderDeliveries.RemoveAll(x => x.Owner == u.Id && ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id);
                return true;
            }
            FeatureAccessService.Require(d.Access, Feature.Reminders, (IGuildUser)u);
            var due = ReadingEventRules.ReminderDue(r, DateTimeOffset.UtcNow);
            if (!d.Reminders.Any(x => x.Owner == u.Id && x.Channel == 0 && ReleaseAccessRules.SessionId(x.Text, x.ReadingSessionId) == id))
                CommunityRules.AddReminder(d, u.Id, 0, due, text, readingSessionId: id);
            return true;
        });
        await SessionDetail(i, u, id);
    }
    private async Task ChangeSession(SocketInteraction i, SocketGuildUser u, string id, bool remove)
    {
        RequireAdmin(u);
        await store.ChangeAuditedAsync(u.Id, remove ? "Usunięto Czytankę" : "Odwołano Czytankę", id, d =>
        {
            var r = ReadingEventRules.Session(d.Integrations, id);
            if (!SessionAccess(u, d.Integrations, r))
                throw new ArgumentException("Termin niedostępny.");
            ReadingEventRules.CancelSession(d, id, remove);
            return true;
        });
        await ReadingSessions(i, u, 0);
    }
    private SocketTextChannel JournalChannel(SocketGuildUser u, CommunityData d)
    {
        var id = d.Integrations.Get(IntegrationSlot.BookJournal);
        if (!d.Integrations.Club.JournalSharing || !Can(u, d.Access, Feature.Library) || !PlaceVisible(u, IntegrationSlot.BookJournal, id) || u.Guild.GetTextChannel(id) is not { } channel ||
            !u.GetPermissions(channel).SendMessages || !u.Guild.CurrentUser.GetPermissions(channel).SendMessages)
            throw new ArgumentException("Dziennik jest wyłączony, niedostępny lub brakuje uprawnień do wysyłania.");
        return channel;
    }
    private async Task JournalHome(SocketInteraction i, SocketGuildUser u)
    {
        var channel = JournalChannel(u, store.Read(x => x));
        var b = Back(u, "events").WithButton("Ukończona książka", Id(u, "journalbooks.0"), row: 0);
        if (Can(u, store.ReadAccess(), Feature.Challenges))
            b.WithButton("Osiągnięcie", Id(u, "journalgoals.0"), row: 0);
        var own = store.ReadSocial(d => d.Social.JournalPublications.Where(x => x.Owner == u.Id).ToArray());
        await Show(i, "📚 Dziennik czytelniczy", $"Zapisane publikacje: {own.Count(x => x.MessageId != 0)} • wymagające sprawdzenia: {own.Count(x => x.MessageId == 0)}.\\n".Replace("\\n", "\n") + "Wybierz własną ukończoną lekturę lub osiągnięcie. Przed wysłaniem zobaczysz treść i odbiorcę. Nie udostępniamy notatek, ocen ani półki.\n[Kanał dziennika](https://discord.com/channels/" + u.Guild.Id + "/" + channel.Id + ")", b);
    }
    private async Task JournalPick(SocketInteraction i, SocketGuildUser u, string kind, int page)
    {
        var channel = JournalChannel(u, store.Read(x => x));
        var b = Back(u, "journal");
        if (kind == "book")
        {
            var books = await library.ReadAsync(u.Id, d => d.Books.Where(x => x.Owner == u.Id && x.Status == "przeczytana" && x.Finished != DateTimeOffset.MinValue && SocialRules.Date(x) <= Today).OrderByDescending(x => x.Finished).ToArray());
            page = Page(b, u, "journalbooks", page, books.Length, 15);
            Select(b, u, "journalpick.book", "Wybierz ukończoną książkę", books.Skip(page * 15).Take(15).Select(x => (x.Title, x.Id.ToString(), (string?)x.Author)));
        }
        else
        {
            FeatureAccessService.Require(store.ReadAccess(), Feature.Challenges, (IGuildUser)u);
            var goals = store.ReadSocial(d => d.Social.Challenges.Where(x => x.Owner == u.Id && !x.Group).OrderByDescending(x => x.Id).ToArray());
            page = Page(b, u, "journalgoals", page, goals.Length, 15);
            Select(b, u, "journalpick.goal", "Wybierz osiągnięte wyzwanie", goals.Skip(page * 15).Take(15).Select(x => (x.Name, x.Id.ToString(), (string?)ChallengeV2Rules.Unit(x))));
        }
        await Show(i, "📚 Wybierz wpis", "Dostępne są tylko własne dane. Osiągnięcie zostanie zweryfikowane przed publikacją.", b);
    }
    private async Task<string> JournalContent(SocketGuildUser u, string kind, int id)
    {
        if (kind == "book")
        {
            var book = await library.GetAsync(u.Id, id) ?? throw new ArgumentException("Książka niedostępna.");
            return ReadingEventRules.BookEntry(book, u.Id, Today);
        }
        if (kind != "goal")
            throw new ArgumentException("Nieznany wpis.");
        FeatureAccessService.Require(store.ReadAccess(), Feature.Challenges, (IGuildUser)u);
        var c = store.ReadSocial(d => SocialRules.Challenge(d.Social, id, u.Id));
        var progress = await library.ReadAsync(u.Id, d => ChallengeV2Rules.PersonalProgress(c, u.Id, d.Books, Today));
        return ReadingEventRules.ChallengeEntry(c, u.Id, progress);
    }
    private async Task JournalPreview(SocketInteraction i, SocketGuildUser u, string kind, int id)
    {
        var channel = JournalChannel(u, store.Read(x => x));
        var content = await JournalContent(u, kind, id);
        var b = Back(u, "journal").WithButton("Opublikuj wpis", Id(u, "jpub." + kind + "." + id + "." + channel.Id + "." + ReadingEventRules.Fingerprint(content)), ButtonStyle.Success, row: 0);
        await Show(i, "Potwierdź publikację", "**" + Safe(content) + "**\nWpis przypisany do Ciebie (wzmianka bez powiadomienia) zostanie wysłany na <#" + channel.Id + ">. Każdy z dostępem do tego kanału będzie mógł go zobaczyć. Usunięcie danych bota nie usuwa wiadomości Discorda.", b);
    }
    private async Task JournalPublish(SocketInteraction i, SocketGuildUser u, string kind, int id, ulong channelId, string fingerprint)
    {
        var channel = JournalChannel(u, store.Read(x => x));
        var content = await JournalContent(u, kind, id);
        if (channel.Id != channelId || ReadingEventRules.Fingerprint(content) != fingerprint)
            throw new ArgumentException("Treść lub kanał się zmieniły. Otwórz aktualny podgląd.");
        var key = ReadingEventRules.JournalKey(kind, id);
        var reservation = await store.ChangeSocialAsync(d =>
        {
            if (JournalChannel(u, d).Id != channelId)
                throw new ArgumentException("Kanał się zmienił.");
            return ReadingEventRules.ReserveJournal(d, u.Id, channelId, key, DateTimeOffset.UtcNow);
        });
        // Reserve before external send; on ambiguous failure do not retry automatically.
        if (JournalChannel(u, store.Read(x => x)).Id != channelId)
            throw new ArgumentException("Kanał zmienił się przed wysłaniem. Wpis zarezerwowany; sprawdź stan w dzienniku.");
        var message = await channel.SendMessageAsync("📚 " + Safe(content) + "\nCzytelnik: <@" + u.Id + ">", allowedMentions: AllowedMentions.None);
        var done = await store.ChangeSocialAsync(d => ReadingEventRules.CompleteJournal(d.Social, reservation, message.Id));
        await Show(i, "📚 Dziennik", done ? $"Opublikowano: [zobacz wpis](https://discord.com/channels/{u.Guild.Id}/{channelId}/{message.Id})." : "Wiadomość wysłana, lecz zapis wymaga sprawdzenia. Nie ponawiaj publikacji.", Back(u, "journal"));
    }
    private async Task Chronicle(SocketInteraction i, SocketGuildUser u, string period)
    {
        var d = store.ReadSocial(x => x);
        if (!FeatureDependencies.Chronicle(d.Access, d.Integrations, ((IGuildUser)u).RoleIds, Admin(u), (slot, id) => FeatureDependencies.Visible(u, slot, id)))
            throw new ArgumentException("Kronika jest wyłączona lub brak dostępnych źródeł.");
        var month = new DateOnly(Today.Year, Today.Month, 1);
        var start = period switch
        {
            "month" => month,
            "previous" => month.AddMonths(-1),
            _ => throw new ArgumentException("Nieznany okres.")
        };
        var end = start.AddMonths(1).AddDays(-1);
        if (end > Today)
            end = Today;
        var sessions = SessionChannels(u, d.Integrations);
        var bingo = Can(u, d.Access, Feature.Bingo);
        var challenges = Can(u, d.Access, Feature.Challenges);
        var club = Can(u, d.Access, Feature.BookClub) && d.Integrations.Club.ReadingArchive;
        var summary = ReadingEventRules.Chronicle(d, start, end, Today, sessions, bingo, challenges, club);
        var lines = new List<string>();
        if (sessions)
            lines.Add("Zaplanowane Czytanki z terminem w okresie: " + summary.Sessions);
        if (bingo)
            lines.Add("Plansze bingo po terminie: " + summary.Boards);
        if (challenges)
            lines.Add("Zakończone wyzwania grupowe: " + summary.Challenges);
        if (club)
            lines.Add("Zarchiwizowane lektury klubu: " + summary.ClubReadings);
        if (Can(u, d.Access, Feature.CommunityStatistics))
        {
            var owners = VisibleStatsOwners(u);
            var totals = owners.Count >= 5 ? await SharedTotals(owners, start, end) : new ReadingTotals(0, 0, 0);
            if (!VisibleStatsOwners(u).SetEquals(owners) || !Can(u, store.ReadAccess(), Feature.CommunityStatistics) || !store.ReadIntegrations().Club.ReadingChronicle)
                throw new ArgumentException("Zgody lub konfiguracja się zmieniły.");
            if (totals.Readers >= 5)
                lines.Add("Dobrowolne statystyki: " + totals.Books + " książek, " + totals.Pages + " stron.");
            else
                lines.Add("Statystyki: za mało aktywnych uczestników.");
        }
        // Recheck the relevant access/configuration after the potentially slow aggregate query.
        var current = store.Read(x => x);
        if (!current.Integrations.Club.ReadingChronicle || d.Integrations.Get(IntegrationSlot.ReadingSessionAnnouncements) != current.Integrations.Get(IntegrationSlot.ReadingSessionAnnouncements) || d.Integrations.Get(IntegrationSlot.ReadingSessionChat) != current.Integrations.Get(IntegrationSlot.ReadingSessionChat) || sessions != SessionChannels(u, current.Integrations) || bingo != Can(u, current.Access, Feature.Bingo) || challenges != Can(u, current.Access, Feature.Challenges) || club != (Can(u, current.Access, Feature.BookClub) && current.Integrations.Club.ReadingArchive))
            throw new ArgumentException("Dostęp się zmienił. Odśwież kronikę.");
        var b = Back(u, "events").WithButton("Ten miesiąc", Id(u, "chronicle.month"), row: 0).WithButton("Poprzedni miesiąc", Id(u, "chronicle.previous"), row: 0);
        await Show(i, "🌴 Kronika Oazy • " + Day(start) + " – " + Day(end), (lines.Count == 0 ? "Brak dostępnych źródeł." : string.Join("\n", lines)) + "\n\nPodsumowanie danych zapisanych w bocie, nie potwierdzenie obecności ani osiągnięć poszczególnych osób. Bez automatycznej publikacji.", b);
    }
}
