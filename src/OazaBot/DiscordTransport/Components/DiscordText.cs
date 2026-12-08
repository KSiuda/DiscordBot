using System.Globalization;
using OazaBot.Infrastructure;

namespace OazaBot.DiscordTransport.Components;

internal static class DiscordText
{
    public static string Clip(string s, int n) => BookIdentity.Clip(s.Replace('\r', ' ').Replace('\n', ' '), n);
    public static string Day(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    public static string Safe(string s) => s.Replace("\\", "\\\\").Replace("*", "\\*").Replace("_", "\\_").Replace((char)96, ' ').Replace("<", "‹").Replace(">", "›").Replace("[", "\\[").Replace("]", "\\]");
}
