namespace OazaBot.Infrastructure;

// Defaults preserve the legacy club. Every new public automation is opt-in.
public enum ClubOption
{
    CandidateCards, MeetingPoll, MonthlyCard, AutoRefreshCard, WinnerCooldown, ProposalLimit, LinkedDiscovery, ClubDm, NativeVoiceEvent, MeetingAnnouncements, MeetingReminderMinutes, ReadingArchive, AutoArchiveReading, PublishArchive, AuthorBookLinks, MatchBookEditions, PostLibraryShortcut, ShelfDiscussionDiscovery, ThreadBookCards, CommunityDiscoveryHome, CommunityPlaceLinks, ReaderCards, ReaderDirectory, CommonReadingDiscovery, ReadingTrends, AdvancedChallenges, AdvancedBingo, NextReadVoting, ReadingSessions, JournalSharing, ReadingChronicle
}
public sealed record ClubOptionDefinition(ClubOption Option, string Label, bool Numeric = false, int Maximum = 30);
public sealed record ClubOptions(bool CandidateCards = false, bool MeetingPoll = false, bool MonthlyCard = false, bool AutoRefreshCard = false,
    bool WinnerCooldown = false, int ProposalLimit = 5, bool LinkedDiscovery = false, bool ClubDm = true, bool NativeVoiceEvent = false, bool MeetingAnnouncements = false, int MeetingReminderMinutes = 0, bool ReadingArchive = false, bool AutoArchiveReading = false, bool PublishArchive = false, bool AuthorBookLinks = false, bool MatchBookEditions = false, bool PostLibraryShortcut = false, bool ShelfDiscussionDiscovery = false, bool ThreadBookCards = false, bool CommunityDiscoveryHome = false, bool CommunityPlaceLinks = false, bool ReaderCards = false, bool ReaderDirectory = false, bool CommonReadingDiscovery = false, bool ReadingTrends = false, bool AdvancedChallenges = false, bool AdvancedBingo = false, bool NextReadVoting = false, bool ReadingSessions = false, bool JournalSharing = false, bool ReadingChronicle = false)
{
    public static IReadOnlyList<ClubOptionDefinition> Definitions
    {
        get;
    } = Array.AsReadOnly(new ClubOptionDefinition[]{
        new(ClubOption.CandidateCards,"Karty kandydatów"),
        new(ClubOption.MeetingPoll,"Ankiety terminów"),
        new(ClubOption.MonthlyCard,"Karta książki miesiąca"),
        new(ClubOption.AutoRefreshCard,"Automatyczne odświeżanie karty"),
        new(ClubOption.WinnerCooldown,"Przerwa dla poprzedniego zwycięzcy"),
        new(ClubOption.ProposalLimit,"Limit propozycji na osobę (0 = bez limitu osobistego)",true),
        new(ClubOption.LinkedDiscovery,"Powiązane dyskusje w biblioteczce"),
        new(ClubOption.ClubDm,"Powiadomienia klubowe DM"),
        new(ClubOption.NativeVoiceEvent,"Wydarzenia w klubowym kanale głosowym"),
        new(ClubOption.MeetingAnnouncements,"Ogłoszenia o spotkaniach"),
        new(ClubOption.MeetingReminderMinutes,"Przypomnienie o spotkaniu (min; 0 = wyłączone)",true,10080),
        new(ClubOption.ReadingArchive,"Archiwum lektur klubowych"),
        new(ClubOption.AutoArchiveReading,"Automatyczne archiwizowanie poprzedniej lektury"),
        new(ClubOption.PublishArchive,"Publikowanie kart archiwalnych"),
        new(ClubOption.AuthorBookLinks,"Powiązywanie własnych postów z książkami"),
        new(ClubOption.MatchBookEditions,"Łączenie wydań według tytułu i autora"),
        new(ClubOption.PostLibraryShortcut,"Dodawanie książek z postów do biblioteczki"),
        new(ClubOption.ShelfDiscussionDiscovery,"Odkrywanie dyskusji według własnych półek"),
        new(ClubOption.ThreadBookCards,"Publiczne karty książek w istniejących postach"),
        new(ClubOption.CommunityDiscoveryHome,"Nowy panel Odkrywaj Oazę"),
        new(ClubOption.CommunityPlaceLinks,"Odkrywanie istniejących kanałów i forów"),
        new(ClubOption.ReaderCards,"Rozbudowane wizytówki czytelników"),
        new(ClubOption.ReaderDirectory,"Dobrowolny katalog czytelników"),
        new(ClubOption.CommonReadingDiscovery,"Odkrywanie wspólnych lektur"),
        new(ClubOption.ReadingTrends,"Rozbudowane trendy czytelnicze"),
        new(ClubOption.AdvancedChallenges,"Rozbudowane wyzwania i własne okresy"),
        new(ClubOption.AdvancedBingo,"Rozbudowany kreator i motywy bingo"),
        new(ClubOption.NextReadVoting,"Pick My Next Read — głosowania z TBR"),
        new(ClubOption.ReadingSessions,"Czytanki — harmonogram i przypomnienia"),
        new(ClubOption.JournalSharing,"Dobrowolne publikowanie wpisów w dzienniku"),
        new(ClubOption.ReadingChronicle,"Kronika Oazy — miesięczne podsumowania")
    });
    public static bool TryOption(string? raw, out ClubOption option) => Enum.TryParse(raw, false, out option) && Enum.IsDefined(option) && option.ToString() == raw;
    public string Value(ClubOption option) => option switch
    {
        ClubOption.CandidateCards => CandidateCards ? "1" : "0",
        ClubOption.MeetingPoll => MeetingPoll ? "1" : "0",
        ClubOption.MonthlyCard => MonthlyCard ? "1" : "0",
        ClubOption.AutoRefreshCard => AutoRefreshCard ? "1" : "0",
        ClubOption.WinnerCooldown => WinnerCooldown ? "1" : "0",
        ClubOption.ProposalLimit => ProposalLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ClubOption.LinkedDiscovery => LinkedDiscovery ? "1" : "0",
        ClubOption.ClubDm => ClubDm ? "1" : "0",
        ClubOption.NativeVoiceEvent => NativeVoiceEvent ? "1" : "0",
        ClubOption.MeetingAnnouncements => MeetingAnnouncements ? "1" : "0",
        ClubOption.MeetingReminderMinutes => MeetingReminderMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ClubOption.ReadingArchive => ReadingArchive ? "1" : "0",
        ClubOption.AutoArchiveReading => AutoArchiveReading ? "1" : "0",
        ClubOption.PublishArchive => PublishArchive ? "1" : "0",
        ClubOption.AuthorBookLinks => AuthorBookLinks ? "1" : "0",
        ClubOption.MatchBookEditions => MatchBookEditions ? "1" : "0",
        ClubOption.PostLibraryShortcut => PostLibraryShortcut ? "1" : "0",
        ClubOption.ShelfDiscussionDiscovery => ShelfDiscussionDiscovery ? "1" : "0",
        ClubOption.ThreadBookCards => ThreadBookCards ? "1" : "0",
        ClubOption.CommunityDiscoveryHome => CommunityDiscoveryHome ? "1" : "0",
        ClubOption.CommunityPlaceLinks => CommunityPlaceLinks ? "1" : "0",
        ClubOption.ReaderCards => ReaderCards ? "1" : "0",
        ClubOption.ReaderDirectory => ReaderDirectory ? "1" : "0",
        ClubOption.CommonReadingDiscovery => CommonReadingDiscovery ? "1" : "0",
        ClubOption.ReadingTrends => ReadingTrends ? "1" : "0",
        ClubOption.AdvancedChallenges => AdvancedChallenges ? "1" : "0",
        ClubOption.AdvancedBingo => AdvancedBingo ? "1" : "0",
        ClubOption.NextReadVoting => NextReadVoting ? "1" : "0",
        ClubOption.ReadingSessions => ReadingSessions ? "1" : "0",
        ClubOption.JournalSharing => JournalSharing ? "1" : "0",
        ClubOption.ReadingChronicle => ReadingChronicle ? "1" : "0",
        _ => throw new ArgumentException("Nieznana opcja.")
    };
    public ClubOptions Set(ClubOption option, string value)
    {
        if (option == ClubOption.MeetingReminderMinutes)
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var minutes) || minutes < 0 || minutes > 10080)
                throw new ArgumentException("Wyprzedzenie musi wynosić 0–10080 minut (do 7 dni).");
            return this with
            {
                MeetingReminderMinutes = minutes
            };
        }
        if (option == ClubOption.ProposalLimit)
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var limit) || limit < 0 || limit > 30)
                throw new ArgumentException("Limit musi wynosić od 0 do 30.");
            return this with
            {
                ProposalLimit = limit
            };
        }
        if (value is not ("0" or "1"))
            throw new ArgumentException("Wybierz włączone lub wyłączone.");
        bool on = value == "1";
        return option switch
        {
            ClubOption.CandidateCards => this with { CandidateCards = on },
            ClubOption.MeetingPoll => this with { MeetingPoll = on },
            ClubOption.MonthlyCard => this with { MonthlyCard = on },
            ClubOption.AutoRefreshCard => this with { AutoRefreshCard = on },
            ClubOption.WinnerCooldown => this with { WinnerCooldown = on },
            ClubOption.LinkedDiscovery => this with { LinkedDiscovery = on },
            ClubOption.ClubDm => this with { ClubDm = on },
            ClubOption.NativeVoiceEvent => this with { NativeVoiceEvent = on },
            ClubOption.MeetingAnnouncements => this with { MeetingAnnouncements = on },
            ClubOption.ReadingArchive => this with { ReadingArchive = on },
            ClubOption.AutoArchiveReading => this with { AutoArchiveReading = on },
            ClubOption.PublishArchive => this with { PublishArchive = on },
            ClubOption.AuthorBookLinks => this with { AuthorBookLinks = on },
            ClubOption.MatchBookEditions => this with { MatchBookEditions = on },
            ClubOption.PostLibraryShortcut => this with { PostLibraryShortcut = on },
            ClubOption.ShelfDiscussionDiscovery => this with { ShelfDiscussionDiscovery = on },
            ClubOption.ThreadBookCards => this with { ThreadBookCards = on },
            ClubOption.CommunityDiscoveryHome => this with { CommunityDiscoveryHome = on },
            ClubOption.CommunityPlaceLinks => this with { CommunityPlaceLinks = on },
            ClubOption.ReaderCards => this with { ReaderCards = on },
            ClubOption.ReaderDirectory => this with { ReaderDirectory = on },
            ClubOption.CommonReadingDiscovery => this with { CommonReadingDiscovery = on },
            ClubOption.ReadingTrends => this with { ReadingTrends = on },
            ClubOption.AdvancedChallenges => this with { AdvancedChallenges = on },
            ClubOption.AdvancedBingo => this with { AdvancedBingo = on },
            ClubOption.NextReadVoting => this with { NextReadVoting = on },
            ClubOption.ReadingSessions => this with { ReadingSessions = on },
            ClubOption.JournalSharing => this with { JournalSharing = on },
            ClubOption.ReadingChronicle => this with { ReadingChronicle = on },
            _ => throw new ArgumentException("Nieznana opcja.")
        };
    }
    public bool CanPublish(bool automatic) => MonthlyCard && (!automatic || AutoRefreshCard);
    public string Label(ClubOptionDefinition definition) => definition.Numeric ? Value(definition.Option) : Value(definition.Option) == "1" ? "Włączone" : "Wyłączone";
    public static Task<bool> ChangeAsync(CommunityStore store, ulong actor, ClubOption option, string value)
        => store.ChangeAuditedAsync(actor, "Ustawienie funkcji", option.ToString(), d => { d.Integrations.Club = d.Integrations.Club.Set(option, value); return true; });
}
