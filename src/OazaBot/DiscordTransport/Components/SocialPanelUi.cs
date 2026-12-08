using Discord;
using Discord.WebSocket;
using OazaBot.DiscordTransport.Interactions;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;

namespace OazaBot.DiscordTransport.Components;

// Stateless UI primitives shared by the social interaction modules.
internal static class SocialPanelUi
{
    public static string Id(SocketGuildUser u, string key) => Id(u.Id, key);
    internal static string Id(ulong owner, string key) => $"social:{owner}:{key}";
    public static string On(bool v) => v ? "włączone" : "wyłączone";
    public static ComponentBuilder Back(SocketGuildUser u, string parent = "home") => Back(u.Id, parent);
    internal static ComponentBuilder Back(ulong owner, string parent = "home") => PanelRows.Create().WithButton("Wstecz", Id(owner, parent), ButtonStyle.Secondary, row: 4).WithButton("Menu główne", $"panel:{owner}:nav:home", ButtonStyle.Secondary, row: 4).WithButton("Zamknij", Id(owner, "close"), ButtonStyle.Secondary, row: 4);
    public static Embed Card(string title, string body) => new EmbedBuilder().WithTitle(Clip(title, 250)).WithDescription(BookIdentity.Clip(body, 4000)).WithColor(new Color(0xD6A34A)).WithFooter("Oaza Czytelników • panel prywatny").Build();
    public static async Task Show(SocketInteraction i, string title, string body, ComponentBuilder b)
    {
        var e = Card(title, body);
        var c = PanelRows.Build(b);
        if (i.HasResponded)
            await i.ModifyOriginalResponseAsync(m => { m.Content = ""; m.Embed = e; m.Components = c; m.AllowedMentions = AllowedMentions.None; });
        else if (i is SocketMessageComponent component)
            await component.UpdateAsync(m => { m.Content = ""; m.Embed = e; m.Components = c; m.AllowedMentions = AllowedMentions.None; });
        else
            await i.RespondAsync(embed: e, components: c, ephemeral: true, allowedMentions: AllowedMentions.None);
    }
    public static Task Ack(SocketInteraction i) => i.HasResponded ? Task.CompletedTask : InteractionTelemetry.ObserveAsync(i, i.DeferAsync(ephemeral: i is SocketSlashCommand || i is SocketModal modal && modal.Message is null));
    public static void Select(ComponentBuilder b, SocketGuildUser u, string key, string placeholder, IEnumerable<(string Label, string Value, string? Desc)> options, int row = 0)
    {
        var choices = options.Take(25).ToArray();
        if (choices.Length == 0)
            return;
        var m = new SelectMenuBuilder().WithCustomId(Id(u, key)).WithPlaceholder(placeholder);
        foreach (var x in choices)
            m.AddOption(Clip(x.Label, 100), x.Value, x.Desc is null ? null : Clip(x.Desc, 100));
        b.WithSelectMenu(m, row: row);
    }
    public static int Page(ComponentBuilder b, SocketGuildUser u, string key, int page, int total, int size = 20)
    {
        page = Math.Clamp(page, 0, Math.Max(0, (total - 1) / size));
        b.WithButton("◀", Id(u, key + "." + (page - 1)), ButtonStyle.Secondary, disabled: page == 0, row: 3).WithButton("▶", Id(u, key + "." + (page + 1)), ButtonStyle.Secondary, disabled: (page + 1) * size >= total, row: 3);
        return page;
    }
    public static ModalBuilder Modal(SocketGuildUser u, string key, string title) => new ModalBuilder().WithCustomId(Id(u, key)).WithTitle(title);
    public static void Choice(ModalBuilder m, string label, string key, IEnumerable<(string, string)> values) => m.AddSelectMenu(label, key, values.Select(x => new SelectMenuOptionBuilder().WithLabel(x.Item1).WithValue(x.Item2)).ToList(), placeholder: "Wybierz");
}
