using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;
using static OazaBot.DiscordTransport.Components.DiscordText;
using static OazaBot.DiscordTransport.Components.SocialPanelUi;
using static OazaBot.DiscordTransport.Interactions.SocialInteractionArguments;

namespace OazaBot.Features.NextRead.Interactions;

internal sealed class NextReadPanel(CommunityStore store, LibraryRepository library)
{
    private static bool NextReadAccess(SocketGuildUser u, CommunityData d, ulong channel)
        => NextReadRules.Enabled(d.Integrations, channel) && FeatureDependencies.Visible(u, IntegrationSlot.NextRead, channel) &&
          FeatureAccessService.Evaluate(d.Access, Feature.Library, (IGuildUser)u).Allowed;
    public async Task NextReadHome(SocketInteraction i, SocketGuildUser u, int page)
    {
        var d = store.ReadSocial(x => x);
        var channel = d.Integrations.Get(IntegrationSlot.NextRead);
        var b = Back(u, "home");
        if (!NextReadAccess(u, d, channel))
        {
            await Show(i, "📚 Pick My Next Read", "Funkcja wyłączona, brak skonfigurowanego kanału lub dostępu. Swoje zapisane dane możesz usunąć przez panel prywatności.", b);
            return;
        }
        var now = DateTimeOffset.UtcNow;
        var list = d.Social.NextReadPolls.Where(p => p.Channel == channel && (ReleaseAccessRules.PollVisible(p, u.Id, now) && (p.Owner == u.Id || u.Guild.GetUser(p.Owner) is { } owner && !owner.IsBot && NextReadAccess(owner, d, channel)))).OrderByDescending(p => p.Id).ToArray();
        page = Page(b, u, "nextlist", page, list.Length, 15);
        Select(b, u, "nextopen", "Wybierz głosowanie", list.Skip(page * 15).Take(15).Select(p => (p.Owner == u.Id ? "Moje głosowanie #" + p.Id : "Głosowanie #" + p.Id + " • " + (u.Guild.GetUser(p.Owner)?.DisplayName ?? "Czytelnik"), p.Id.ToString(), (string?)(p.Open(now) ? "Aktywne" : "Zakończone"))));
        b.WithButton("Nowe głosowanie z TBR", Id(u, "nextcreate.0"), ButtonStyle.Success, row: 1);
        await Show(i, "📚 Pick My Next Read", $"Wybierz 2–5 książek z TBR i pozwól społeczności zagłosować przez 48 godzin. Udostępniasz tylko wybrane tytuły, autorów i swój udział. Głosy są prywatne, sumy po zamknięciu widzą autor i głosujący.\n\n[Kanał dyskusji](https://discord.com/channels/{u.Guild.Id}/{channel})\nGłosowania dostępne w tym panelu: {list.Length}.", b);
    }
    public async Task NextReadCreate(SocketInteraction i, SocketGuildUser u, int page)
    {
        var d = store.ReadSocial(x => x);
        var channel = d.Integrations.Get(IntegrationSlot.NextRead);
        if (!NextReadAccess(u, d, channel))
            throw new ArgumentException("Brak dostępu do głosowań.");
        var books = await library.ReadAsync(u.Id, d => d.Books.Where(b => b.Owner == u.Id && b.Status == "planowana").OrderByDescending(b => b.Id).ToArray());
        var b = Back(u, "nextlist.0");
        page = Page(b, u, "nextcreate", page, books.Length, 25);
        var shown = books.Skip(page * 25).Take(25).ToArray();
        if (shown.Length >= 2)
        {
            var menu = new SelectMenuBuilder().WithCustomId(Id(u, "nextpick." + channel)).WithPlaceholder("Udostępnij 2–5 książek z tej strony").WithMinValues(2).WithMaxValues(Math.Min(5, shown.Length));
            foreach (var book in shown)
                menu.AddOption(Clip(book.Title, 100), book.Id.ToString(), Clip(book.Author, 100));
            b.WithSelectMenu(menu, row: 0);
        }
        await Show(i, "📚 Nowe głosowanie", "Wybranie 2–5 książek i zatwierdzenie wyboru utworzy głosowanie widoczne w panelu dla uprawnionych osób z dostępem do kanału. Nie wysyłamy wiadomości. Wybierz książki z jednej strony; możesz zmienić stronę przed zatwierdzeniem.", b);
    }
    public async Task NextReadSave(SocketMessageComponent i, SocketGuildUser u, ulong channel)
    {
        var d = store.ReadSocial(x => x);
        if (!NextReadAccess(u, d, channel))
            throw new ArgumentException("Kanał lub ustawienia się zmieniły.");
        var ids = i.Data.Values.Select(Num).ToArray();
        var books = await library.ReadAsync(u.Id, d => d.Books.Where(b => ids.Contains(b.Id)).ToArray());
        if (ids.Length != books.Length)
            throw new ArgumentException("Wybrane książki nie są już dostępne.");
        var id = await store.ChangeSocialAsync(d =>
        {
            if (!NextReadAccess(u, d, channel))
                throw new ArgumentException("Kanał lub uprawnienia się zmieniły.");
            return NextReadRules.Create(d, u.Id, channel, books, DateTimeOffset.UtcNow);
        });
        await NextReadDetail(i, u, id);
    }
    private NextReadPoll RequirePoll(SocketGuildUser u, CommunityData d, int id, bool management = false)
    {
        var p = NextReadRules.Find(d.Social, id);
        if (!NextReadAccess(u, d, p.Channel) || !ReleaseAccessRules.PollVisible(p, u.Id, DateTimeOffset.UtcNow) || p.Owner != u.Id && (management || u.Guild.GetUser(p.Owner) is not { } owner || owner.IsBot || !NextReadAccess(owner, d, p.Channel)))
            throw new ArgumentException("Głosowanie niedostępne.");
        return p;
    }
    public void EnsureCanDelete(SocketGuildUser u, int id)
        => RequirePoll(u, store.ReadSocial(x => x), id, true);
    public async Task NextReadDetail(SocketInteraction i, SocketGuildUser u, int id)
    {
        var d = store.ReadSocial(x => x);
        var p = RequirePoll(u, d, id);
        var now = DateTimeOffset.UtcNow;
        var open = p.Open(now);
        var own = p.Owner == u.Id;
        var b = Back(u, "nextlist.0");
        var winners = NextReadRules.Winners(p, now);
        var lines = p.Choices.Select(x => $"• {Safe(x.Title)} — {Safe(x.Author)}" + (open ? "" : $" • {NextReadRules.Count(p, x.BookId)} głosów" + (winners.Contains(x.BookId) ? " ★" : ""))).ToList();
        if (open && !own)
        {
            Select(b, u, "nextvote." + id, "Oddaj lub zmień głos", p.Choices.Select(x => (x.Title, x.BookId.ToString(), (string?)x.Author)));
            if (p.Votes.TryGetValue(u.Id, out var vote))
            {
                lines.Add("Twój głos: " + Safe(p.Choices.Single(x => x.BookId == vote).Title));
                b.WithButton("Wycofaj głos", Id(u, "nextwithdraw." + id), row: 1);
            }
        }
        if (own)
        {
            if (open)
                b.WithButton("Zakończ głosowanie", Id(u, "nextclose." + id), row: 1);
            b.WithButton("Usuń głosowanie", Id(u, "nextdelete." + id), ButtonStyle.Danger, row: 1);
            if (!open && winners.Length > 0)
                Select(b, u, "nextstart." + id, "Zacznij zwycięską książkę", p.Choices.Where(x => winners.Contains(x.BookId)).Select(x => (x.Title, x.BookId.ToString(), (string?)x.Author)));
        }
        lines.Add(open ? $"Koniec: <t:{p.Deadline.ToUnixTimeSeconds()}:F>." : winners.Length == 0 ? "Zakończone bez głosów." : winners.Length > 1 ? "Remis — autor wybiera spośród zwycięzców." : "Zakończone.");
        await Show(i, "📚 Głosowanie #" + id, string.Join("\n", lines), b);
    }
    public async Task NextReadChange(SocketInteraction i, SocketGuildUser u, int id, string action, int? bookId = null)
    {
        await store.ChangeSocialAsync(d =>
        {
            RequirePoll(u, d, id, action is "close" or "delete");
            if (action is "close" or "delete")
                NextReadRules.Close(d, id, u.Id, action == "delete");
            else
                NextReadRules.Vote(d, id, u.Id, bookId, DateTimeOffset.UtcNow);
            return true;
        });
        if (action == "delete")
            await NextReadHome(i, u, 0);
        else
            await NextReadDetail(i, u, id);
    }
    public async Task NextReadStart(SocketInteraction i, SocketGuildUser u, int id, int bookId)
    {
        var p = RequirePoll(u, store.ReadSocial(x => x), id, true);
        if (!NextReadRules.Winners(p, DateTimeOffset.UtcNow).Contains(bookId))
            throw new ArgumentException("Wybierz zwycięską książkę.");
        var choice = p.Choices.Single(x => x.BookId == bookId);
        await library.ChangeAsync(u.Id, d =>
        {
            var current = RequirePoll(u, store.ReadSocial(x => x), id, true);
            if (!NextReadRules.Winners(current, DateTimeOffset.UtcNow).Contains(bookId))
                throw new ArgumentException("Wynik się zmienił.");
            int k = d.Books.FindIndex(x => x.Id == bookId && x.Owner == u.Id && x.Status == "planowana" && BookIdentity.Clip(x.Title, 180) == choice.Title && BookIdentity.Clip(x.Author, 120) == choice.Author);
            if (k < 0)
                throw new ArgumentException("Książka nie jest już na TBR lub została zmieniona.");
            d.Books[k] = d.Books[k] with
            {
                Status = "czytana",
                Progress = 0
            };
            return true;
        });
        await Show(i, "📚 Miłego czytania!", "Książka przeniesiona na półkę Czytam.", Back(u, "nextlist.0"));
    }
}
