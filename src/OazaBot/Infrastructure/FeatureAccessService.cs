using Discord;
namespace OazaBot.Infrastructure;

public enum Feature { Library, ReaderProfile, Reminders, BookClub, BuddyRead, Bingo, Challenges, LiteraryContests, CommunityStatistics, RandomTbr }
public sealed class FeaturePolicy
{
    public Dictionary<ulong,int> LevelRoles { get; set; } = new();
    public Dictionary<Feature,int> Minimum { get; set; } = new();
    public ulong ClubRoleId { get; set; }
    public int Threshold(Feature feature)=>Minimum.GetValueOrDefault(feature,-2);
    public FeaturePolicy Snapshot()=>new(){LevelRoles=new(LevelRoles),Minimum=new(Minimum),ClubRoleId=ClubRoleId};
}
public readonly record struct AccessDecision(bool Allowed,string Message);
public static class FeatureAccessService
{
    public static int Level(FeaturePolicy policy,IReadOnlyCollection<ulong> roles)=>roles.Select(role=>policy.LevelRoles.GetValueOrDefault(role)).DefaultIfEmpty(0).Max();
    public static bool IsAdmin(IGuildUser? member)=>member?.GuildPermissions.ManageGuild==true;
    public static bool ShowButton(AccessDecision decision,bool admin)=>decision.Allowed||admin;
    public static AccessDecision Evaluate(FeaturePolicy policy,Feature feature,IGuildUser member)=>Evaluate(policy,feature,member.RoleIds,IsAdmin(member));
    public static AccessDecision Evaluate(FeaturePolicy policy,Feature feature,IReadOnlyCollection<ulong> roles,bool admin=false)
    {
        var threshold=policy.Threshold(feature);
        if(threshold==-1)return new(false,"Funkcja wyłączona dla wszystkich.");
        if(admin)return new(true,"");
        if(feature==Feature.BookClub)return policy.ClubRoleId==0?new(false,"Administrator musi skonfigurować rolę klubu."):roles.Contains(policy.ClubRoleId)?new(true,""):new(false,"Wymagana rola klubu książki.");
        return threshold<0?new(false,"Funkcja dostępna tylko dla administracji."):Level(policy,roles)>=threshold?new(true,""):new(false,$"Wymagany poziom dostępu: {threshold}.");
    }
    public static void Require(FeaturePolicy policy,Feature feature,IGuildUser member)=>Require(policy,feature,member.RoleIds,IsAdmin(member));
    public static void Require(FeaturePolicy policy,Feature feature,IReadOnlyCollection<ulong> roles,bool admin=false)
    {var decision=Evaluate(policy,feature,roles,admin);if(!decision.Allowed)throw new ArgumentException(decision.Message);}
    public static string Label(Feature f)=>f switch{
        Feature.Library=>"Biblioteczka",Feature.ReaderProfile=>"Profile czytelnicze",Feature.Reminders=>"Przypomnienia",Feature.BookClub=>"Klub książki",Feature.BuddyRead=>"Buddy Read",Feature.Bingo=>"Bingo",Feature.Challenges=>"Wyzwania",Feature.LiteraryContests=>"Konkursy literackie",Feature.CommunityStatistics=>"Statystyki Oazy",Feature.RandomTbr=>"Losuj z TBR",_=>f.ToString()};
    public static Feature? Command(string key)=>key switch{
        "biblioteczka" or "ksiazki"=>Feature.Library,"przypomnienia" or "przypomnienie"=>Feature.Reminders,"klub" or "klub-komendy"=>Feature.BookClub,_=>null};
    private static Feature? PanelRoute(string route)=>route switch{"books"=>Feature.Library,"reminders"=>Feature.Reminders,"club" or "clubadmin"=>Feature.BookClub,_=>null};
    public static Feature? PanelComponent(string id)
    {
        var p=id.Split(':');if(p.Length!=4)return null;
        if(p[2]=="vote")return Feature.BookClub;
        if(p[2] is "nav" or "action")return PanelRoute(p[3]);
        if(p[2]=="close")return null;
        var a=p[3].Split('.');
        if(p[2]=="modal"&&a[0]!="ux")return PanelRoute(a[0]);
        if(a[0]=="ux")a=a[1..];
        if(a.Length==0)return null;
        return a[0] switch{
            "shelf" or "books" or "book" or "librarysearch" or "bookdate" or "pastcalendar" or "pastday" or "bookedit" or "bookdone" or "bookremove" or "import"=>Feature.Library,
            "reminders" or "reminder" or "remdetail" or "remedit" or "remdelay" or "rempause" or "remremove"=>Feature.Reminders,
            "current" or "proposal" or "modlist" or "modproposal" or "roundnone"=>Feature.BookClub,
            "search" or "confirm" when a.Length>1=>PanelRoute(a[1]),
            "calendar" or "date" when a.Length>1=>a[1] is "reminder" or "group"||a[1].StartsWith("reschedule-")?Feature.Reminders:a[1]=="daily"?null:Feature.BookClub,
            _=>null};
    }
    public static Feature? SocialAction(string[] a)
    {
        if(a.Length==0)throw new ArgumentException("Nieznana operacja.");
        return a[0] switch{
            "home" or "close" or "privacysettings" or "erase" or "eraseyes"=>null,
            "privacy" when a.Length==3&&a[2]=="0"=>null,
            "privacy" when a.Length==3&&a[1]=="stats"=>Feature.CommunityStatistics,
            "profile" or "bio" or "reader" or "readerpage" or "privacy"=>Feature.ReaderProfile,
            "buddy" or "buddypage" or "buddycreate" or "buddyselect" or "buddyjoin" or "buddyleave" or "buddyprogress" or "progressvalue" or "buddythread"=>Feature.BuddyRead,
            "bingo" or "bingopage" or "boardselect" or "board" or "boardcreate" or "cell" or "clearcell" or "graphic"=>Feature.Bingo,
            "challenge" or "challengepage" or "challengecreate" or "challengeselect" or "challengejoin" or "challengeleave"=>Feature.Challenges,
            "contest" or "contestpage" or "contestfilter" or "contestselect" or "contestrem" or "watch" or "unwatch"=>Feature.LiteraryContests,
            "stats" or "stat"=>Feature.CommunityStatistics,
            "tbr" or "reroll" or "startbook"=>Feature.RandomTbr,
            "pick" or "pickbook" or "confirm" or "confirmed" when a.Length>1=>a[1] switch{"buddy"=>Feature.BuddyRead,"board" or "bingo"=>Feature.Bingo,"challenge"=>Feature.Challenges,_=>throw new ArgumentException("Nieznana operacja.")},
            _=>throw new ArgumentException("Nieznana operacja.")};
    }
}
