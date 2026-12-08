namespace OazaBot.Infrastructure;

public sealed record GuildEnrollment(ulong Id, bool Enabled);
public static class GuildEnrollmentRules
{
    public const int MaxActive = 10, MaxRetained = 50;
    public static void Validate(ulong primary, IReadOnlyCollection<GuildEnrollment> rows)
    {
        if (primary == 0 || rows.Any(x => x.Id == 0) || rows.Select(x => x.Id).Distinct().Count() != rows.Count ||
            !rows.Any(x => x.Id == primary && x.Enabled) || rows.Count > MaxRetained || rows.Count(x => x.Enabled) > MaxActive)
            throw new InvalidDataException("Invalid guild enrollment state.");
    }
    public static void RequireChange(ulong primary, IReadOnlyCollection<GuildEnrollment> rows, ulong id, bool enabled, bool joined)
    {
        Validate(primary, rows);
        if (id == 0 || id == primary && !enabled)
            throw new ArgumentException("Nie można dezaktywować głównego serwera.");
        var existing = rows.SingleOrDefault(x => x.Id == id);
        if (!enabled && existing is null)
            throw new ArgumentException("Serwer nie został wcześniej autoryzowany.");
        if (enabled && !joined)
            throw new ArgumentException("Najpierw zaproś bota na serwer i poczekaj na połączenie Discord.");
        if (enabled && existing?.Enabled != true && rows.Count(x => x.Enabled) >= MaxActive)
            throw new ArgumentException("Limit aktywnych serwerów: " + MaxActive + ".");
        if (enabled && existing is null && rows.Count >= MaxRetained)
            throw new ArgumentException("Limit zachowanych zakresów: " + MaxRetained + ". Skontaktuj się z operatorem magazynu.");
    }
}
