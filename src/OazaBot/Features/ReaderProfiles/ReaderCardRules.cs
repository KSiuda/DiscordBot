using OazaBot.Infrastructure;

namespace OazaBot.Features.ReaderProfiles;

public static class ReaderCardRules
{
    public static string CleanFavorites(string input)
    {
        var lines = input.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length > 5 || lines.Any(x => x.Length > 100 || x.Any(char.IsControl)))
            throw new ArgumentException("Podaj maksymalnie 5 ulubionych książek, po jednej w wierszu (do 100 znaków każda).");
        if (lines.Distinct(StringComparer.OrdinalIgnoreCase).Count() != lines.Length)
            throw new ArgumentException("Ulubione książki nie mogą się powtarzać.");
        return string.Join("\n", lines);
    }
    public static string CleanInterests(string input)
    {
        var value = input.Trim();
        if (value.Length > 200 || value.Any(char.IsControl))
            throw new ArgumentException("Zainteresowania: do 200 znaków, w jednym wierszu.");
        return value;
    }
    public static bool Listed(ReaderProfile p) => p.ShareProfile && p.ListInDirectory;
    public static ulong[] Directory(ClubOptions options, SocialData social, ulong viewer, Func<ulong, bool> available)
        => !options.ReaderDirectory ? [] : social.Profiles.Where(x => x.Key != 0 && x.Key != viewer && Listed(x.Value) && available(x.Key)).Select(x => x.Key).Order().ToArray();
    public static ReaderProfile Edit(ReaderProfile p, string bio, string interests, string favorites)
    {
        if (bio.Length > 300)
            throw new ArgumentException("Opis: maksymalnie 300 znaków.");
        return p with
        {
            Bio = bio.Trim(),
            Interests = CleanInterests(interests),
            Favorites = CleanFavorites(favorites)
        };
    }
}
