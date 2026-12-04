namespace OazaBot.Infrastructure;

public enum ClubPhase { Collecting, Voting, Results, Reading }

public static class ClubLifecycle
{
    // Older stores have no phase. A closed archived round is identified by its globally unique proposal IDs.
    public static ClubPhase Phase(CommunityData d)
    {
        if(d.VotingOpen)return ClubPhase.Voting;
        if(d.Phase is {} phase && phase!=ClubPhase.Voting)return phase;
        var last=d.ClubHistory.LastOrDefault();
        if(d.Votes.Count>0||last is not null&&d.Proposals.Count>0&&last.Proposals.Any(p=>d.Proposals.Any(x=>x.Id==p.Id)))
            return d.CurrentClubBook is {} book&&d.Proposals.Any(p=>p.Id==book.Id)?ClubPhase.Reading:ClubPhase.Results;
        return ClubPhase.Collecting;
    }
    public static string Label(ClubPhase phase)=>phase switch
    {
        ClubPhase.Collecting=>"Zbieranie propozycji",
        ClubPhase.Voting=>"Głosowanie",
        ClubPhase.Results=>"Wyniki głosowania",
        _=>"Wspólne czytanie"
    };
    public static void RequireCollecting(CommunityData d)
    {
        if(Phase(d)!=ClubPhase.Collecting)throw new ArgumentException("Lista propozycji jest zamknięta. Poczekaj na nową rundę.");
    }
    public static void CheckRound(CommunityData d,string expected)
    {
        if(expected.Length>0&&d.RoundId!=expected)throw new ArgumentException("Runda się zmieniła. Otwórz panel ponownie.");
    }
    public static void Open(CommunityData d,string name,DateTimeOffset? deadline)
    {
        RequireCollecting(d);
        if(d.Proposals.Count<2)throw new ArgumentException("Potrzeba co najmniej dwóch propozycji.");
        d.Votes.Clear();d.ClubPending.Clear();d.RoundId=Guid.NewGuid().ToString("N");d.RoundName=name;d.VotingDeadline=deadline;
        d.Phase=ClubPhase.Voting;d.VotingOpen=true;
    }
    public static bool RemoveProposal(CommunityData d,int id,ulong owner,bool admin)
    {
        RequireCollecting(d);return d.Proposals.RemoveAll(p=>p.Id==id&&(admin||p.Owner==owner))>0;
    }
    public static Proposal SelectBook(CommunityData d,int id)
    {
        if(Phase(d)!=ClubPhase.Results)throw new ArgumentException("Najpierw zakończ głosowanie.");
        var book=d.Proposals.FirstOrDefault(p=>p.Id==id)??throw new ArgumentException("Propozycja nie istnieje.");
        d.CurrentClubBook=book;d.Meeting=null;d.Phase=ClubPhase.Reading;return book;
    }
    public static void NewRound(CommunityData d)
    {
        if(Phase(d)==ClubPhase.Voting)throw new ArgumentException("Najpierw zamknij głosowanie.");
        d.Proposals.Clear();d.Votes.Clear();d.ClubPending.Clear();d.RoundId=Guid.NewGuid().ToString("N");
        d.RoundName="Klub książki";d.VotingDeadline=null;d.VotingOpen=false;d.Phase=ClubPhase.Collecting;
    }
}
