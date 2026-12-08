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
    private async Task Close(SocketInteraction i, SocketGuildUser u, string kind, int id)
    {
        await store.ChangeSocialAsync(d =>
        {
            if (kind == "buddy")
            {
                var g = SocialRules.Buddy(d.Social, id);
                if (g.Owner != u.Id && !Admin(u))
                    throw new ArgumentException("Brak uprawnień.");
                int k = d.Social.Buddies.FindIndex(x => x.Id == id);
                d.Social.Buddies[k] = g with
                {
                    Closed = true
                };
            }
            else if (kind == "board")
            {
                RequireAdmin(u);
                var b = SocialRules.Board(d.Social, id);
                d.Social.Boards[d.Social.Boards.FindIndex(x => x.Id == id)] = b with
                {
                    Closed = true
                };
            }
            else if (kind == "challenge")
            {
                var c = SocialRules.Challenge(d.Social, id, u.Id);
                if (c.Owner != u.Id && !(c.Group && Admin(u)))
                    throw new ArgumentException("Brak uprawnień.");
                d.Social.Challenges[d.Social.Challenges.FindIndex(x => x.Id == id)] = c with
                {
                    Closed = true,
                    ClosedOn = Today,
                    End = Today < c.End && Today >= c.Start ? Today : c.End
                };
            }
            else
                throw new ArgumentException("Nieznana operacja.");
            if (Admin(u))
                CommunityStore.RecordAdmin(d, u.Id, "Zamknięcie " + kind, id.ToString());
            return true;
        });
        await Render(i, u, kind switch
        {
            "board" => "bingo",
            _ => kind
        });
    }
}
