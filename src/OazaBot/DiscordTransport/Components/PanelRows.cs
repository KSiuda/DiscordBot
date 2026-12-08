using Discord;
namespace OazaBot.DiscordTransport.Components;

// Discord.Net appends missing rows instead of padding to the requested index.
// Reserve all five positions before composing a panel and remove empty rows in one pass.
public static class PanelRows
{
    public static ComponentBuilder Create() => new ComponentBuilder().WithRows(Enumerable.Range(0, ComponentBuilder.MaxActionRowCount).Select(_ => new ActionRowBuilder()));
    public static ComponentBuilder Confirmation(string confirmId, string cancelId, string confirmLabel) => Create()
        .WithButton(confirmLabel, confirmId, ButtonStyle.Danger, row: 0)
        .WithButton("Anuluj", cancelId, ButtonStyle.Secondary, row: 0);
    public static MessageComponent Build(ComponentBuilder builder) => builder.WithRows(builder.ActionRows.Where(row => row.Components.Count > 0).ToArray()).Build();
}
