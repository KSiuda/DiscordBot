using System.Text;

namespace OazaBot.Infrastructure;

public static class BookIdentity
{
    public static string? Isbn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var s = new string(value.Where(c => char.IsAsciiDigit(c) || c is 'X' or 'x').ToArray()).ToUpperInvariant();
        if (s.Length == 10 && s[..9].All(char.IsAsciiDigit) && (char.IsAsciiDigit(s[9]) || s[9] == 'X'))
        {
            if (s.Select((c, i) => (c == 'X' ? 10 : c - '0') * (10 - i)).Sum() % 11 != 0)
                return null;
            var prefix = "978" + s[..9];
            return prefix + ((10 - prefix.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10) % 10);
        }
        if (s.Length == 13 && s.All(char.IsAsciiDigit) && s.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10 == 0)
            return s;
        return null;
    }
    public static string Normalize(string s) => string.Join(" ", s.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    public static bool Same(Book a, Book b)
    {
        if (a.Source == b.Source && !string.IsNullOrEmpty(a.Source) && !string.IsNullOrEmpty(a.ExternalId) && a.ExternalId == b.ExternalId)
            return true;
        var ai = Isbn(a.Isbn);
        var bi = Isbn(b.Isbn);
        if (ai is not null && bi is not null)
            return ai == bi;
        return Normalize(a.Title) == Normalize(b.Title) && Normalize(a.Author) == Normalize(b.Author);
    }
    public static string Clip(string s, int max) => s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];
}
