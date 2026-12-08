namespace OazaBot.Infrastructure;

public sealed record OptionSection(string Route, string Label, ClubOption[] Options);
public static class OptionSections
{
    public static IReadOnlyList<OptionSection> All
    {
        get;
    } = Array.AsReadOnly(new OptionSection[]{
        new("optclub","Klub: rundy i lektury",[ClubOption.CandidateCards,ClubOption.WinnerCooldown,ClubOption.ProposalLimit,ClubOption.MonthlyCard,ClubOption.AutoRefreshCard]),
        new("optmeeting","Klub: spotkania i powiadomienia",[ClubOption.MeetingPoll,ClubOption.ClubDm,ClubOption.NativeVoiceEvent,ClubOption.MeetingAnnouncements,ClubOption.MeetingReminderMinutes]),
        new("optarchive","Klub: archiwum",[ClubOption.ReadingArchive,ClubOption.AutoArchiveReading,ClubOption.PublishArchive]),
        new("optbooks","Książki i dyskusje",[ClubOption.LinkedDiscovery,ClubOption.AuthorBookLinks,ClubOption.MatchBookEditions,ClubOption.PostLibraryShortcut,ClubOption.ShelfDiscussionDiscovery,ClubOption.ThreadBookCards]),
        new("optsocial","Społeczność i profile",[ClubOption.CommunityDiscoveryHome,ClubOption.CommunityPlaceLinks,ClubOption.ReaderCards,ClubOption.ReaderDirectory,ClubOption.CommonReadingDiscovery,ClubOption.ReadingTrends]),
        new("optevents","Wydarzenia czytelnicze",[ClubOption.AdvancedChallenges,ClubOption.AdvancedBingo,ClubOption.NextReadVoting,ClubOption.ReadingSessions,ClubOption.JournalSharing,ClubOption.ReadingChronicle])
    });
    public static bool IsSection(string route) => All.Any(x => x.Route == route);
    public static OptionSection Get(string route) => All.SingleOrDefault(x => x.Route == route) ?? throw new ArgumentException("Nieznana kategoria ustawień.");
    public static string RouteFor(ClubOption option) => All.Single(x => x.Options.Contains(option)).Route;
    public static bool Allows(string route, ClubOption option) => route == "cluboptions" || IsSection(route) && Get(route).Options.Contains(option);
}
