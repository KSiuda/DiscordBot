namespace OazaBot.Infrastructure;

// Defaults preserve the legacy club. Every new public automation is opt-in.
public enum ClubOption { CandidateCards, MeetingPoll, MonthlyCard, AutoRefreshCard, WinnerCooldown, ProposalLimit, LinkedDiscovery, ClubDm, NativeVoiceEvent }
public sealed record ClubOptionDefinition(ClubOption Option,string Label,bool Numeric=false);
public sealed record ClubOptions(bool CandidateCards=false,bool MeetingPoll=false,bool MonthlyCard=false,bool AutoRefreshCard=false,
    bool WinnerCooldown=false,int ProposalLimit=5,bool LinkedDiscovery=false,bool ClubDm=true,bool NativeVoiceEvent=false)
{
    public static IReadOnlyList<ClubOptionDefinition> Definitions {get;}=Array.AsReadOnly(new ClubOptionDefinition[]{
        new(ClubOption.CandidateCards,"Karty kandydatów"),
        new(ClubOption.MeetingPoll,"Ankiety terminów"),
        new(ClubOption.MonthlyCard,"Karta książki miesiąca"),
        new(ClubOption.AutoRefreshCard,"Automatyczne odświeżanie karty"),
        new(ClubOption.WinnerCooldown,"Przerwa dla poprzedniego zwycięzcy"),
        new(ClubOption.ProposalLimit,"Limit propozycji na osobę (0 = bez limitu osobistego)",true),
        new(ClubOption.LinkedDiscovery,"Powiązane dyskusje w biblioteczce"),
        new(ClubOption.ClubDm,"Powiadomienia klubowe DM"),
        new(ClubOption.NativeVoiceEvent,"Wydarzenia w klubowym kanale głosowym")
    });
    public static bool TryOption(string? raw,out ClubOption option)=>Enum.TryParse(raw,false,out option)&&Enum.IsDefined(option)&&option.ToString()==raw;
    public string Value(ClubOption option)=>option switch{
        ClubOption.CandidateCards=>CandidateCards?"1":"0",ClubOption.MeetingPoll=>MeetingPoll?"1":"0",
        ClubOption.MonthlyCard=>MonthlyCard?"1":"0",ClubOption.AutoRefreshCard=>AutoRefreshCard?"1":"0",
        ClubOption.WinnerCooldown=>WinnerCooldown?"1":"0",ClubOption.ProposalLimit=>ProposalLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ClubOption.LinkedDiscovery=>LinkedDiscovery?"1":"0",ClubOption.ClubDm=>ClubDm?"1":"0",ClubOption.NativeVoiceEvent=>NativeVoiceEvent?"1":"0",
        _=>throw new ArgumentException("Nieznana opcja.")
    };
    public ClubOptions Set(ClubOption option,string value)
    {
        if(option==ClubOption.ProposalLimit){
            if(!int.TryParse(value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var limit)||limit<0||limit>30)
                throw new ArgumentException("Limit musi wynosić od 0 do 30.");
            return this with{ProposalLimit=limit};
        }
        if(value is not ("0" or "1"))throw new ArgumentException("Wybierz włączone lub wyłączone.");
        bool on=value=="1";
        return option switch{
            ClubOption.CandidateCards=>this with{CandidateCards=on},
            ClubOption.MeetingPoll=>this with{MeetingPoll=on},
            ClubOption.MonthlyCard=>this with{MonthlyCard=on},
            ClubOption.AutoRefreshCard=>this with{AutoRefreshCard=on},
            ClubOption.WinnerCooldown=>this with{WinnerCooldown=on},
            ClubOption.LinkedDiscovery=>this with{LinkedDiscovery=on},
            ClubOption.ClubDm=>this with{ClubDm=on},
            ClubOption.NativeVoiceEvent=>this with{NativeVoiceEvent=on},
            _=>throw new ArgumentException("Nieznana opcja.")
        };
    }
    public bool CanPublish(bool automatic)=>MonthlyCard&&(!automatic||AutoRefreshCard);
    public string Label(ClubOptionDefinition definition)=>definition.Numeric?Value(definition.Option):Value(definition.Option)=="1"?"Włączone":"Wyłączone";
    public static Task<bool> ChangeAsync(CommunityStore store,ulong actor,ClubOption option,string value)
        =>store.ChangeAuditedAsync(actor,"Ustawienie funkcji",option.ToString(),d=>{d.Integrations.Club=d.Integrations.Club.Set(option,value);return true;});
}
