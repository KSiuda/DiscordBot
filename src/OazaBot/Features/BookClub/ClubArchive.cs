using Discord;
using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub;

// A record of a selected club reading, not an inferred voting winner.
// No proposer, voter or attendee identity is stored in this archive.
public sealed record ClubArchiveEntry(string Id, int? SourceBookId, string Title, string Author, string? CoverUrl, DateOnly Month,
    DateTimeOffset? Meeting, ulong EventId, int? VotesForBook, int? VotesTotal, int Revision = 0);
public static class ClubArchiveRules
{
    private static readonly TimeZoneInfo Warsaw = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
    public const int Limit = 500;
    private static DateOnly Month(DateTimeOffset date)
    {
        var local = TimeZoneInfo.ConvertTime(date, Warsaw);
        return new(local.Year, local.Month, 1);
    }
    public static bool Capture(CommunityData d, DateTimeOffset now)
    {
        if (!d.Integrations.Club.ReadingArchive || !d.Integrations.Club.AutoArchiveReading || d.CurrentClubBook is not { } book)
            return false;
        if (d.ReadingArchive.Any(x => x.SourceBookId == book.Id))
            return false;
        if (d.ReadingArchive.Count >= Limit)
            return false;
        var result = d.ClubHistory.LastOrDefault(x => x.Proposals.Any(p => p.Id == book.Id));
        var meeting = d.Meeting is { } m && m.BookId == book.Id ? m : null;
        var chosen = d.Integrations.Club.MeetingPoll ? ClubMeetingPollRules.SelectedDate(d) : null;
        var date = meeting?.Start ?? chosen;
        // The meeting date is the best available month, then actual closed round date.
        var month = Month(date ?? result?.Closed ?? now);
        if (d.ReadingArchive.Any(x => x.Month == month && BookIdentity.Normalize(x.Title) == BookIdentity.Normalize(book.Title) && BookIdentity.Normalize(x.Author) == BookIdentity.Normalize(book.Author)))
            return false;
        d.ReadingArchive.Add(new(Guid.NewGuid().ToString("N"), book.Id, book.Title, book.Author, CatalogJson.SafeCover(book.CoverUrl),
            month, date, meeting?.EventId ?? 0,
            result?.Counts.GetValueOrDefault(book.Id), result?.Counts.Values.Sum()));
        return true;
    }
    public static ClubArchiveEntry Import(CommunityData d, string title, string author, string month, string? cover)
    {
        if (!d.Integrations.Club.ReadingArchive)
            throw new ArgumentException("Archiwum lektur jest wyłączone.");
        title = title.Trim();
        author = author.Trim();
        if (title.Length is < 1 or > 180 || author.Length is < 1 or > 120 || title.Any(char.IsControl) || author.Any(char.IsControl))
            throw new ArgumentException("Podaj poprawny tytuł i autora.");
        if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
            throw new ArgumentException("Podaj miesiąc: RRRR-MM.");
        if (date > Month(DateTimeOffset.UtcNow))
            throw new ArgumentException("Miesiąc nie może być przyszły.");
        if (d.ReadingArchive.Any(x => x.Month == date && BookIdentity.Normalize(x.Title) == BookIdentity.Normalize(title) && BookIdentity.Normalize(x.Author) == BookIdentity.Normalize(author)))
            throw new ArgumentException("Taka lektura jest już w archiwum tego miesiąca.");
        if (d.ReadingArchive.Count >= Limit)
            throw new ArgumentException("Archiwum osiągnęło limit.");
        var safe = CatalogJson.SafeCover(cover);
        if (!string.IsNullOrWhiteSpace(cover) && safe is null)
            throw new ArgumentException("Podaj poprawny adres HTTPS okładki lub pozostaw puste.");
        var item = new ClubArchiveEntry(Guid.NewGuid().ToString("N"), null, title, author, safe, date, null, 0, null, null);
        d.ReadingArchive.Add(item);
        return item;
    }
    public static ClubArchiveEntry Get(CommunityData d, string id, int revision)
    {
        if (!d.Integrations.Club.ReadingArchive)
            throw new ArgumentException("Archiwum lektur jest wyłączone.");
        var entry = d.ReadingArchive.SingleOrDefault(x => x.Id == id && x.Revision == revision);
        return entry ?? throw new ArgumentException("Wpis zmienił się. Otwórz archiwum ponownie.");
    }
    public static ClubArchiveEntry Edit(CommunityData d, string id, int revision, string title, string author, string month, string? cover)
    {
        var old = Get(d, id, revision);
        if (d.Integrations.PendingArchiveCard?.EntryId == id)
            throw new ArgumentException("Najpierw odzyskaj publikację karty.");
        var index = d.ReadingArchive.IndexOf(old);
        // Reuse import validation in a detached state, preserving aggregate history and source identity.
        var validation = d.Snapshot();
        validation.ReadingArchive.RemoveAll(x => x.Id == id);
        var value = Import(validation, title, author, month, cover);
        var updated = old with
        {
            Title = value.Title,
            Author = value.Author,
            Month = value.Month,
            CoverUrl = value.CoverUrl,
            Revision = checked(old.Revision + 1)
        };
        d.ReadingArchive[index] = updated;
        return updated;
    }
    public static void Remove(CommunityData d, string id, int revision)
    {
        var old = Get(d, id, revision);
        if (d.Integrations.PendingArchiveCard?.EntryId == id)
            throw new ArgumentException("Najpierw odzyskaj publikację karty.");
        d.ReadingArchive.Remove(old);
        // Retain the publication reference. Removing metadata does not delete a Discord message.
    }
    public static ClubArchiveEntry[] Entries(CommunityData d) => d.ReadingArchive.OrderByDescending(x => x.Month).ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id).ToArray();
    public static Embed Render(ClubArchiveEntry entry, ulong guildId, int position, int total, string? marker = null)
    {
        var e = new EmbedBuilder().WithAuthor("📚 Archiwum lektur klubowych").WithTitle(BookIdentity.Clip(entry.Title, 256)).WithDescription(BookIdentity.Clip(entry.Author, 120))
            .WithColor(new Color(0xD6A34A)).AddField("Miesiąc", entry.Month.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("pl-PL")))
            .WithFooter(marker ?? $"{position}/{total}");
        if (entry.Meeting is { } date)
            e.AddField("Spotkanie", $"<t:{date.ToUnixTimeSeconds()}:F>");
        if (entry.VotesForBook is int votes && entry.VotesTotal is int totalVotes)
            e.AddField("Głosy w rundzie", $"{votes} z {totalVotes}", true);
        if (CatalogJson.SafeCover(entry.CoverUrl) is { } cover)
            e.WithThumbnailUrl(cover);
        return e.Build();
    }
}
