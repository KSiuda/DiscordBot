using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub;

public enum ClubPhase
{
    Collecting, Voting, Results, Reading
}

public static class ClubLifecycle
{
    // Older stores have no phase. A closed archived round is identified by its globally unique proposal IDs.
    public static ClubPhase Phase(CommunityData d)
    {
        if (d.VotingOpen)
            return ClubPhase.Voting;
        if (d.Phase is { } phase && phase != ClubPhase.Voting)
            return phase;
        var last = d.ClubHistory.LastOrDefault();
        if (d.Votes.Count > 0 || last is not null && d.Proposals.Count > 0 && last.Proposals.Any(p => d.Proposals.Any(x => x.Id == p.Id)))
            return d.CurrentClubBook is { } book && d.Proposals.Any(p => p.Id == book.Id) ? ClubPhase.Reading : ClubPhase.Results;
        return ClubPhase.Collecting;
    }
    public static string Label(ClubPhase phase) => phase switch
    {
        ClubPhase.Collecting => "Zbieranie propozycji",
        ClubPhase.Voting => "Głosowanie",
        ClubPhase.Results => "Wyniki głosowania",
        _ => "Wspólne czytanie"
    };
    public static void RequireCollecting(CommunityData d)
    {
        if (Phase(d) != ClubPhase.Collecting)
            throw new ArgumentException("Lista propozycji jest zamknięta. Poczekaj na nową rundę.");
    }
    // The existing selected reading is the previous winner during the next collecting phase.
    // Anonymous historical winners (after erasure) do not impose a personal restriction.
    public static void RequireProposal(CommunityData d, ulong owner, string title, string author)
    {
        RequireCollecting(d);
        if (owner == 0)
            throw new ArgumentException("Nieprawidłowy uczestnik.");
        if (d.Integrations.Club.WinnerCooldown && d.CurrentClubBook?.Owner == owner)
            throw new ArgumentException("Twoja propozycja została poprzednią lekturą klubu. W tej rundzie odpoczywasz od proponowania.");
        if (d.Integrations.Club.ProposalLimit > 0 && d.Proposals.Count(p => p.Owner == owner) >= d.Integrations.Club.ProposalLimit)
            throw new ArgumentException($"Limit propozycji na osobę: {d.Integrations.Club.ProposalLimit}. Najpierw wycofaj wcześniejszą propozycję.");
        if (d.Proposals.Count >= 30)
            throw new ArgumentException("Limit 30 propozycji w rundzie.");
        if (d.Proposals.Any(p => BookIdentity.Normalize(p.Title) == BookIdentity.Normalize(title) && BookIdentity.Normalize(p.Author) == BookIdentity.Normalize(author)))
            throw new ArgumentException("Ta książka już jest na liście.");
    }
    public static void CheckRound(CommunityData d, string expected)
    {
        if (expected.Length > 0 && d.RoundId != expected)
            throw new ArgumentException("Runda się zmieniła. Otwórz panel ponownie.");
    }
    public static void Open(CommunityData d, string name, DateTimeOffset? deadline)
    {
        RequireCollecting(d);
        if (d.Proposals.Count < 2)
            throw new ArgumentException("Potrzeba co najmniej dwóch propozycji.");
        d.Votes.Clear();
        d.ClubPending.Clear();
        d.RoundId = Guid.NewGuid().ToString("N");
        d.RoundName = name;
        d.VotingDeadline = deadline;
        d.Phase = ClubPhase.Voting;
        d.VotingOpen = true;
    }
    public static bool RemoveProposal(CommunityData d, int id, ulong owner, bool admin)
    {
        RequireCollecting(d);
        return d.Proposals.RemoveAll(p => p.Id == id && (admin || p.Owner == owner)) > 0;
    }
    public static Proposal SelectBook(CommunityData d, int id)
    {
        if (d.Integrations.PendingClubEvent is not null)
            throw new ArgumentException("Najpierw odzyskaj lub zwolnij rezerwację wydarzenia.");
        if (Phase(d) != ClubPhase.Results)
            throw new ArgumentException("Najpierw zakończ głosowanie.");
        var book = d.Proposals.FirstOrDefault(p => p.Id == id) ?? throw new ArgumentException("Propozycja nie istnieje.");
        ClubArchiveRules.Capture(d, DateTimeOffset.UtcNow);
        d.CurrentClubBook = book;
        d.Meeting = null;
        d.MeetingPoll = null;
        d.Phase = ClubPhase.Reading;
        return book;
    }
    public static void NewRound(CommunityData d)
    {
        if (Phase(d) == ClubPhase.Voting)
            throw new ArgumentException("Najpierw zamknij głosowanie.");
        d.Proposals.Clear();
        d.Votes.Clear();
        d.ClubPending.Clear();
        d.RoundId = Guid.NewGuid().ToString("N");
        d.RoundName = "Klub książki";
        d.VotingDeadline = null;
        d.VotingOpen = false;
        d.Phase = ClubPhase.Collecting;
    }
}
