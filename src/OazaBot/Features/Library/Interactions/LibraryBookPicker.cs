using Discord;
using Discord.WebSocket;
using OazaBot.Features.Bingo;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;

namespace OazaBot.Features.Library.Interactions;

// Shared owner-scoped book selection for Buddy Read and Bingo.
internal sealed class LibraryBookPicker(CommunityStore store, LibraryRepository library)
{
    public async Task PickBook(SocketInteraction i, SocketGuildUser u, string mode, int board, int cell, int page)
    {
        FeatureAccessService.Require(store.ReadAccess(), Feature.Library, (IGuildUser)u);
        var books = await library.ReadAsync(u.Id, d => d.Books.OrderByDescending(x => x.Id).ToArray());
        if (mode == "bingo")
        {
            var (b, entries) = store.ReadBingo(board, u.Id);
            books = BingoV2Rules.AvailableBooks(b, u.Id, cell, books, entries, SocialRules.Today);
        }
        var parent = mode == "bingo" ? "board." + board : "buddy";
        var buttons = Back(u, parent);
        page = Page(buttons, u, $"pick.{mode}.{board}.{cell}", page, books.Length);
        Select(buttons, u, $"pickbook.{mode}.{board}.{cell}", "Wybierz książkę", books.Skip(page * 20).Take(20).Select(x => (x.Title, x.Id.ToString(), (string?)x.Author)));
        await Show(i, "📚 Wybierz książkę", books.Length == 0 ? "Brak pasujących książek. Dodaj książkę w biblioteczce." : $"{books.Length} książek • strona {page + 1}", buttons);
    }
}
