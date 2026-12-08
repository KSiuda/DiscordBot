namespace OazaBot.Infrastructure;

public sealed record AccessAuditEntry(DateTimeOffset At, ulong Actor, string Target, string Before, string After);
public static class AccessAuditRules
{
    public const int Limit = 500;
    public static void Record(List<AccessAuditEntry> entries, FeaturePolicy before, FeaturePolicy after, ulong actor, DateTimeOffset at)
    {
        void Add(string target, string oldValue, string newValue)
        {
            if (oldValue != newValue)
                entries.Add(new(at, actor, target, oldValue, newValue));
        }
        static string Rule(RoleAccessRule rule) => rule.Mode switch
        {
            AccessMode.Administration => "administracja",
            AccessMode.Disabled => "wyłączone",
            AccessMode.Everyone => "wszyscy",
            AccessMode.Roles => "role: " + string.Join(", ", rule.RoleIds.Order()),
            _ => "nieznany tryb"
        };
        foreach (var f in Enum.GetValues<Feature>())
            Add(FeatureAccessService.Label(f), Rule(before.Rule(f)), Rule(after.Rule(f)));
        if (entries.Count > Limit)
            entries.RemoveRange(0, entries.Count - Limit);
    }
}
