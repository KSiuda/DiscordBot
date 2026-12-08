namespace OazaBot.Infrastructure;

public sealed record OperatorGuildCounts(int Reminders, int Paused, int Due, int ClubPending, int Profiles, int BuddyGroups, int BingoBoards, int Challenges, bool DailyConfigured, int DisabledModules, int AuditRecords);
