using System.Globalization;
using Discord;
using Discord.WebSocket;
using OazaBot.Features.Challenges;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;

namespace OazaBot.Infrastructure;

public sealed partial class SocialFeature
{
    private async Task OpenAdvancedChallenge(SocketMessageComponent c, SocketGuildUser u)
    {
        if (!store.ReadIntegrations().Club.AdvancedChallenges)
            throw new ArgumentException("Rozbudowane wyzwania są wyłączone.");
        var m = Modal(u, "challengeadvanced", "Nowe wyzwanie — własny okres").AddTextInput("Nazwa", "name", maxLength: 100);
        Choice(m, "Uczestnictwo", "group", new[] { ("Tylko dla mnie", "0"), ("Wspólny cel serwera", "1") });
        Choice(m, "Kryterium", "unit", new[] { ("Książki", "books"), ("Strony", "pages"), ("Różni autorzy (osobiste)", "authors"), ("Dni ukończenia (osobiste)", "days") });
        m.AddTextInput("Cel liczbowy", "target", maxLength: 7, placeholder: "np. 20");
        m.AddTextInput("Daty od / do (RRRR-MM-DD / RRRR-MM-DD)", "period", value: $"{Today:yyyy-MM-dd} / {Today.AddDays(29):yyyy-MM-dd}", maxLength: 25);
        await c.RespondWithModalAsync(m.Build());
    }
    private async Task CreateAdvancedChallenge(SocketModal m, SocketGuildUser u, Func<string, string> get)
    {
        var today = Today;
        if (!ChallengeV2Rules.TryPeriod(get("period"), today, out var start, out var end) || get("group") is not ("0" or "1"))
            throw new ArgumentException("Podaj poprawny okres: RRRR-MM-DD / RRRR-MM-DD (do roku, nie zakończony).");
        var id = await store.ChangeSocialAsync(d =>
        {
            FeatureAccessService.Require(d.Access, Feature.Challenges, (IGuildUser)u);
            return ChallengeV2Rules.Create(d, u.Id, get("name"), get("group") == "1", get("unit"), Num(get("target")), start, end, today);
        });
        await ChallengeDetail(m, u, id);
    }
}
