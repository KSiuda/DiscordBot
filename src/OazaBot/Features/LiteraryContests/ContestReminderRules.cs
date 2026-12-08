namespace OazaBot.Features.LiteraryContests;

internal static class ContestReminderRules
{
    public static DateTimeOffset Due(DateOnly deadline, int days)
    {
        if (days is not (1 or 3 or 7))
            throw new ArgumentException("Nieprawidłowy termin.");
        var local = deadline.AddDays(-days).ToDateTime(new TimeOnly(9, 0));
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }
}
