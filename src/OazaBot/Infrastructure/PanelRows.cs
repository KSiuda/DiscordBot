using Discord;
namespace OazaBot.Infrastructure;

// Discord.Net appends missing rows instead of padding to the requested index.
// Reserve all five positions before composing a panel and remove empty rows in one pass.
public static class PanelRows
{
    public static ComponentBuilder Create()=>new ComponentBuilder().WithRows(Enumerable.Range(0,ComponentBuilder.MaxActionRowCount).Select(_=>new ActionRowBuilder()));
    public static MessageComponent Build(ComponentBuilder builder)=>builder.WithRows(builder.ActionRows.Where(row=>row.Components.Count>0).ToArray()).Build();
}
