using Discord;
using Discord.WebSocket;

namespace OazaBot.Infrastructure;

public sealed record NextReadChoice(int BookId, string Title, string Author);
public sealed record NextReadPoll(int Id, ulong Owner, ulong Channel, DateTimeOffset Deadline, NextReadChoice[] Choices, Dictionary<ulong, int> Votes, bool Closed = false)
{
    public NextReadPoll Snapshot() => this with { Choices = [.. Choices], Votes = new(Votes) };
    public bool Open(DateTimeOffset now) => !Closed && now < Deadline;
}
public static class NextReadRules
{
    public static bool Enabled(ServerIntegrations s, ulong channel) => s.Club.NextReadVoting && channel != 0 && s.Get(IntegrationSlot.NextRead) == channel;
    public static NextReadPoll Find(SocialData d, int id) => d.NextReadPolls.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Głosowanie niedostępne.");
    public static int Create(CommunityData d, ulong owner, ulong channel, IEnumerable<Book> books, DateTimeOffset now)
    {
        if (!Enabled(d.Integrations, channel) || owner == 0)
            throw new ArgumentException("Głosowania są niedostępne.");
        var selected = books.ToArray();
        if (selected.Length is < 2 or > 5 || selected.Any(x => x.Owner != owner || x.Status != "planowana" || x.Id <= 0) || selected.Select(x => x.Id).Distinct().Count() != selected.Length)
            throw new ArgumentException("Wybierz 2–5 różnych książek z własnego TBR.");
        if (selected.Select(x => (BookIdentity.Normalize(x.Title), BookIdentity.Normalize(x.Author))).Distinct().Count() != selected.Length)
            throw new ArgumentException("Wybierz różne tytuły.");
        if (d.Social.NextReadPolls.Count >= 100 || d.Social.NextReadPolls.Count(x => x.Owner == owner) >= 5 || d.Social.NextReadPolls.Any(x => x.Owner == owner && x.Open(now)))
            throw new ArgumentException("Limit głosowań. Usuń zakończone głosowanie lub zamknij aktywne.");
        var id = d.NextId++;
        d.Social.NextReadPolls.Add(new(id, owner, channel, now.AddHours(48), selected.Select(x => new NextReadChoice(x.Id, BookIdentity.Clip(x.Title, 180), BookIdentity.Clip(x.Author, 120))).ToArray(), new()));
        return id;
    }
    public static void Vote(CommunityData d, int id, ulong voter, int? bookId, DateTimeOffset now)
    {
        var p = Find(d.Social, id);
        if (!Enabled(d.Integrations, p.Channel) || !p.Open(now) || voter == 0 || voter == p.Owner)
            throw new ArgumentException("Głosowanie zakończone lub niedostępne.");
        if (bookId is null)
        {
            p.Votes.Remove(voter);
            return;
        }
        if (!p.Choices.Any(x => x.BookId == bookId))
            throw new ArgumentException("Nieznany kandydat.");
        if (!p.Votes.ContainsKey(voter) && (p.Votes.Count >= 2500 || d.Social.NextReadPolls.Sum(x => x.Votes.Count) >= 25000))
            throw new ArgumentException("Limit głosów.");
        p.Votes[voter] = bookId.Value;
    }
    public static void Close(CommunityData d, int id, ulong actor, bool remove)
    {
        var p = Find(d.Social, id);
        if (actor != p.Owner || actor == 0)
            throw new ArgumentException("Tylko autor może zarządzać głosowaniem.");
        if (remove)
            d.Social.NextReadPolls.Remove(p);
        else
            d.Social.NextReadPolls[d.Social.NextReadPolls.IndexOf(p)] = p with
            {
                Closed = true
            };
    }
    public static int Count(NextReadPoll p, int bookId) => p.Votes.Values.Count(x => x == bookId);
    public static int[] Winners(NextReadPoll p, DateTimeOffset now)
    {
        if (p.Open(now) || p.Votes.Count == 0)
            return [];
        var max = p.Choices.Max(x => Count(p, x.BookId));
        return p.Choices.Where(x => Count(p, x.BookId) == max).Select(x => x.BookId).ToArray();
    }
    public static int Erase(SocialData d, ulong owner)
    {
        var n = d.NextReadPolls.RemoveAll(x => x.Owner == owner);
        foreach (var p in d.NextReadPolls)
            if (p.Votes.Remove(owner))
                n++;
        return n;
    }
}
public sealed partial class SocialFeature
{
    private bool NextReadAccess(SocketGuildUser u, CommunityData d, ulong channel)
        => NextReadRules.Enabled(d.Integrations, channel) && PlaceVisible(u, IntegrationSlot.NextRead, channel) &&
          FeatureAccessService.Evaluate(d.Access, Feature.Library, (IGuildUser)u).Allowed;
    private async Task NextReadHome(SocketInteraction i, SocketGuildUser u, int page)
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
    private async Task NextReadCreate(SocketInteraction i, SocketGuildUser u, int page)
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
    private async Task NextReadSave(SocketMessageComponent i, SocketGuildUser u, ulong channel)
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
    private async Task NextReadDetail(SocketInteraction i, SocketGuildUser u, int id)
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
    private async Task NextReadChange(SocketInteraction i, SocketGuildUser u, int id, string action, int? bookId = null)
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
    private async Task NextReadStart(SocketInteraction i, SocketGuildUser u, int id, int bookId)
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
