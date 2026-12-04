namespace OazaBot.Infrastructure;

public sealed record AccessAuditEntry(DateTimeOffset At,ulong Actor,string Target,string Before,string After);
public static class AccessAuditRules
{
    public const int Limit=500;
    public static void Record(List<AccessAuditEntry> entries,FeaturePolicy before,FeaturePolicy after,ulong actor,DateTimeOffset at)
    {
        void Add(string target,string oldValue,string newValue){if(oldValue!=newValue)entries.Add(new(at,actor,target,oldValue,newValue));}
        static string Threshold(int value)=>value switch{-2=>"administracja",-1=>"wyłączone",0=>"wszyscy",var n=>n.ToString(System.Globalization.CultureInfo.InvariantCulture)};
        foreach(var f in Enum.GetValues<Feature>())Add(FeatureAccessService.Label(f),Threshold(before.Threshold(f)),Threshold(after.Threshold(f)));
        Add("Rola klubu",before.ClubRoleId.ToString(),after.ClubRoleId.ToString());
        foreach(var role in before.LevelRoles.Keys.Union(after.LevelRoles.Keys).Order())
            Add("Rola "+role,before.LevelRoles.TryGetValue(role,out var old)?old.ToString():"brak",after.LevelRoles.TryGetValue(role,out var next)?next.ToString():"brak");
        if(entries.Count>Limit)entries.RemoveRange(0,entries.Count-Limit);
    }
}
