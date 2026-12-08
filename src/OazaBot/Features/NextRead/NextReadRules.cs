using OazaBot.Infrastructure;

namespace OazaBot.Features.NextRead;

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
