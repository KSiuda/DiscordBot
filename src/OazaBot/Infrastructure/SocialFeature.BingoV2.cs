using Discord;
using Discord.WebSocket;
using OazaBot.Features.Bingo;
using OazaBot.Features.Challenges;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionAccess;

namespace OazaBot.Infrastructure;

public sealed partial class SocialFeature
{
    private async Task BingoTemplates(SocketInteraction i, SocketGuildUser u)
    {
        RequireAdmin(u);
        if (!store.ReadIntegrations().Club.AdvancedBingo)
            throw new ArgumentException("Rozbudowane bingo jest wyłączone.");
        var b = Back(u, "bingo");
        Select(b, u, "boardtemplate", "Wybierz szablon", BingoV2Rules.Templates.Select(x => (x.Name, x.Key, (string?)null)));
        await Show(i, "🎲 Kreator Bingo 2.0", "Wybierz gotowy zestaw kategorii lub pustą planszę. Kategorie, nazwa, okres i motyw będą edytowalne przed zapisaniem.", b);
    }
    private async Task OpenBingoTemplate(SocketMessageComponent c, SocketGuildUser u, string key)
    {
        RequireAdmin(u);
        if (!store.ReadIntegrations().Club.AdvancedBingo)
            throw new ArgumentException("Rozbudowane bingo jest wyłączone.");
        var t = BingoV2Rules.Template(key);
        var m = Modal(u, "boardadvanced", "Kreator Bingo 2.0")
            .AddTextInput("Nazwa planszy", "name", value: key == "custom" ? null : t.Name, maxLength: 100)
            .AddTextInput("9 lub 25 kategorii (po jednej wierszem)", "cells", TextInputStyle.Paragraph, value: key == "custom" ? null : t.Categories, maxLength: 2100)
            .AddTextInput("Daty od / do (RRRR-MM-DD / RRRR-MM-DD)", "period", value: $"{Today:yyyy-MM-dd} / {Today.AddDays(29):yyyy-MM-dd}", maxLength: 25);
        Choice(m, "Motyw grafiki", "theme", new[] { ("Oaza", "oasis"), ("Nocny", "night"), ("Papierowy", "paper") });
        await c.RespondWithModalAsync(m.Build());
    }
    private async Task SaveAdvancedBoard(SocketModal m, SocketGuildUser u, Func<string, string> get)
    {
        RequireAdmin(u);
        var today = Today;
        if (!ChallengeV2Rules.TryPeriod(get("period"), today, out var start, out var end))
            throw new ArgumentException("Podaj poprawny okres: RRRR-MM-DD / RRRR-MM-DD.");
        var id = await store.ChangeAuditedAsync(u.Id, "Utworzono bingo", "plansza", d =>
        {
            FeatureAccessService.Require(d.Access, Feature.Bingo, (IGuildUser)u);
            return BingoV2Rules.Create(d, get("name"), get("cells"), start, end, get("theme"), today);
        }, social: true);
        await BoardDetail(m, u, id);
    }
}
