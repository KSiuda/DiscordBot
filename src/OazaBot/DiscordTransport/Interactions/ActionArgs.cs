using System.Globalization;
using Discord.WebSocket;

namespace OazaBot.DiscordTransport.Interactions;

// Shared argument reader for the existing slash-command and panel adapters.
public sealed record ActionArgs(string Name, IReadOnlyDictionary<string, object?> Values)
{
    public static ActionArgs From(SocketSlashCommandDataOption sub) => new(sub.Name, sub.Options.ToDictionary(x => x.Name, x => (object?)x.Value));

    public object? Get(string name) => Values.GetValueOrDefault(name);
    public string StringValue(string name) => Get(name) as string ?? "";
    public int IntValue(string name) => checked(Convert.ToInt32(Get(name), CultureInfo.InvariantCulture));

    public string RequiredText(string name, int max)
    {
        var value = StringValue(name).Trim();
        if (value.Length == 0 || value.Length > max)
            throw new ArgumentException($"Pole {name}: wymagane 1–{max} znaków.");
        return value;
    }

    public int IntInRange(string name, int min, int max)
    {
        var value = IntValue(name);
        if (value < min || value > max)
            throw new ArgumentException($"Pole {name}: zakres {min}–{max}.");
        return value;
    }
}
