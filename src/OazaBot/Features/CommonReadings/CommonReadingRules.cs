using OazaBot.Infrastructure;

namespace OazaBot.Features.CommonReadings;

// A narrow projection: no notes, ratings, completion dates, progress or page counts.
public sealed record SharedReading(ulong Owner, string Title, string Author, string? Isbn, string Status)
{
    public static SharedReading From(Book b) => new(b.Owner, b.Title, b.Author, b.Isbn, b.Status);
}
public sealed record CommonReading(string Title, string Author, string Mine, string Theirs);
public static class CommonReadingRules
{
    public const int BatchSize = 10;
    public static bool Consented(ReaderProfile p) => p.ShareProfile && p.ShareLibrary && p.ShareCommonReadings;
    public static bool Enabled(ClubOptions options, ReaderProfile p, bool profileAccess, bool libraryAccess)
        => options.CommonReadingDiscovery && Consented(p) && profileAccess && libraryAccess;
    public static ulong[] Candidates(ClubOptions options, SocialData social, ulong viewer, Func<ulong, bool> available)
        => !options.CommonReadingDiscovery || !Consented(SocialRules.Profile(social, viewer)) ? [] :
            social.Profiles.Where(x => x.Key != 0 && x.Key != viewer && Consented(x.Value) && available(x.Key)).Select(x => x.Key).Order().ToArray();
    public static bool ActiveStatus(string status) => status is "planowana" or "czytana" or "przeczytana";
    public static CommonReading[] Compare(ulong viewer, ulong target, IEnumerable<SharedReading> own, IEnumerable<SharedReading> other, bool editions)
    {
        if (viewer == 0 || target == 0 || viewer == target)
            return [];
        var mine = own.Where(b => b.Owner == viewer && ActiveStatus(b.Status)).ToArray();
        var theirs = other.Where(b => b.Owner == target && ActiveStatus(b.Status)).ToArray();
        var names = theirs.ToLookup(x => (BookIdentity.Normalize(x.Title), BookIdentity.Normalize(x.Author)));
        var isbns = theirs.Where(x => BookIdentity.Isbn(x.Isbn) is not null).ToLookup(x => BookIdentity.Isbn(x.Isbn)!);
        var used = new HashSet<(string, string)>();
        var result = new List<CommonReading>();
        foreach (var b in mine.OrderBy(x => x.Status == "czytana" ? 0 : x.Status == "planowana" ? 1 : 2).ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase))
        {
            var key = (BookIdentity.Normalize(b.Title), BookIdentity.Normalize(b.Author));
            if (!used.Add(key))
                continue;
            var isbn = BookIdentity.Isbn(b.Isbn);
            var candidate = names[key].AsEnumerable();
            if (isbn is not null)
                candidate = candidate.Concat(isbns[isbn]);
            var identity = new ConnectedBook(b.Title, b.Author, isbn);
            var match = candidate.FirstOrDefault(x => identity.Matches(x.Title, x.Author, x.Isbn, editions));
            if (match is not null)
                result.Add(new(b.Title, b.Author, b.Status, match.Status));
            else
                used.Remove(key);
        }
        return result.ToArray();
    }
}
