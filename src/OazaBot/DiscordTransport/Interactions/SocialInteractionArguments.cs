namespace OazaBot.DiscordTransport.Interactions;

internal static class SocialInteractionArguments
{
    public static int Num(string s) => int.TryParse(s, out var n) ? n : throw new ArgumentException("Nieprawidłowy wybór.");
    public static ulong UserId(string s) => ulong.TryParse(s, out var n) && n != 0 ? n : throw new ArgumentException("Nieprawidłowy wybór.");
}
