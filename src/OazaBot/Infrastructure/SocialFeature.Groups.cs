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
        switch (kind)
        {
            case "buddy":
                await _buddyRead.CloseAsync(u, id);
                break;
            case "board":
                await _bingo.CloseAsync(u, id);
                break;
            case "challenge":
                await _challenges.CloseAsync(u, id);
                break;
            default:
                throw new ArgumentException("Nieznana operacja.");
        }
        await Render(i, u, kind switch
        {
            "board" => "bingo",
            _ => kind
        });
    }
}
