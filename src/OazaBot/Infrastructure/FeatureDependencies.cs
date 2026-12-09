using Discord;
using Discord.WebSocket;

namespace OazaBot.Infrastructure;

public enum CommandAudience
{
    Hidden, Administration, Members
}
public sealed record OptionRequirements(Feature[] Features, ClubOption[] Options, IntegrationSlot[] Channels, bool AnyBookForum = false, bool Meeting = false);
public static class FeatureDependencies
{
    private static readonly Feature[] SocialFeatures = [Feature.ReaderProfile, Feature.BuddyRead, Feature.Bingo, Feature.Challenges, Feature.LiteraryContests, Feature.CommunityStatistics, Feature.RandomTbr];
    private static readonly IntegrationSlot[] Forums = [IntegrationSlot.BuddyRead, IntegrationSlot.Reviews, IntegrationSlot.BookDiscussions, IntegrationSlot.Challenges, IntegrationSlot.Tbr];
    public static Feature[] Parents(Feature f) => f is Feature.BuddyRead or Feature.Bingo or Feature.Challenges or Feature.RandomTbr ? [Feature.Library] : [];
    public static bool Disabled(FeaturePolicy policy, Feature f) => policy.Mode(f) == AccessMode.Disabled || Parents(f).Any(p => Disabled(policy, p));
    public static string Describe(FeaturePolicy policy, Feature f)
    {
        if (Disabled(policy, f))
            return "zablokowane";
        var all = Parents(f).Prepend(f).ToArray();
        if (all.Any(x => policy.Mode(x) == AccessMode.Administration))
            return "tylko administracja";
        if (all.All(x => policy.Mode(x) == AccessMode.Everyone))
            return "wszyscy";
        return "wybrane role (wymagania wszystkich modułów)";
    }
    private static bool Open(FeaturePolicy p, Feature f, IReadOnlyCollection<ulong> roles, bool admin) => FeatureAccessService.Evaluate(p, f, roles, admin).Allowed;
    public static bool Sessions(ServerIntegrations s, Func<IntegrationSlot, ulong, bool> visible) => s.Club.ReadingSessions &&
        new[] { IntegrationSlot.ReadingSessionAnnouncements, IntegrationSlot.ReadingSessionChat }.All(x => s.Get(x) != 0 && visible(x, s.Get(x)));
    public static bool Journal(FeaturePolicy p, ServerIntegrations s, IReadOnlyCollection<ulong> roles, bool admin, Func<IntegrationSlot, ulong, bool> visible)
        => s.Club.JournalSharing && Open(p, Feature.Library, roles, admin) && s.Get(IntegrationSlot.BookJournal) != 0 && visible(IntegrationSlot.BookJournal, s.Get(IntegrationSlot.BookJournal));
    public static bool NextRead(FeaturePolicy p, ServerIntegrations s, IReadOnlyCollection<ulong> roles, bool admin, Func<IntegrationSlot, ulong, bool> visible)
        => s.Club.NextReadVoting && Open(p, Feature.Library, roles, admin) && s.Get(IntegrationSlot.NextRead) != 0 && visible(IntegrationSlot.NextRead, s.Get(IntegrationSlot.NextRead));
    public static bool Chronicle(FeaturePolicy p, ServerIntegrations s, IReadOnlyCollection<ulong> roles, bool admin, Func<IntegrationSlot, ulong, bool> visible)
        => s.Club.ReadingChronicle && (Sessions(s, visible) || Open(p, Feature.Bingo, roles, admin) || Open(p, Feature.Challenges, roles, admin) || Open(p, Feature.CommunityStatistics, roles, admin) || s.Club.ReadingArchive && Open(p, Feature.BookClub, roles, admin));
    public static bool Events(FeaturePolicy p, ServerIntegrations s, IReadOnlyCollection<ulong> roles, bool admin, Func<IntegrationSlot, ulong, bool> visible)
        => Sessions(s, visible) || Journal(p, s, roles, admin, visible) || Chronicle(p, s, roles, admin, visible);
    public static bool Places(FeaturePolicy p, ServerIntegrations s, IReadOnlyCollection<ulong> roles, bool admin, Func<IntegrationSlot, ulong, bool> visible)
        => CommunityDiscoveryRules.Places(s, Open(p, Feature.BookClub, roles, admin), visible).Length > 0;
    public static bool Activities(FeaturePolicy p, IReadOnlyCollection<ulong> roles, bool admin)
        => new[] { Feature.BuddyRead, Feature.Bingo, Feature.Challenges }.Any(f => Open(p, f, roles, admin));
    public static bool Social(FeaturePolicy p, ServerIntegrations s, IReadOnlyCollection<ulong> roles, bool admin, Func<IntegrationSlot, ulong, bool> visible)
        => SocialFeatures.Any(f => Open(p, f, roles, admin)) || Events(p, s, roles, admin, visible) || NextRead(p, s, roles, admin, visible) || Places(p, s, roles, admin, visible);
    public static bool Home(FeaturePolicy p, ServerIntegrations s, IReadOnlyCollection<ulong> roles, bool admin, Func<IntegrationSlot, ulong, bool> visible)
        => Enum.GetValues<Feature>().Any(f => Open(p, f, roles, admin)) || Social(p, s, roles, admin, visible);
    public static bool Visible(SocketGuildUser user, IntegrationSlot slot, ulong id)
    {
        if (id == 0 || user.Guild.GetChannel(id) is not { } channel)
            return false;
        var definition = ServerIntegrationRules.Definition(slot);
        if (definition.Kind == IntegrationKind.Forum && channel is not SocketForumChannel)
            return false;
        if (definition.Kind == IntegrationKind.Text && (channel is not SocketTextChannel || channel.GetType() != typeof(SocketTextChannel)))
            return false;
        var member = user.GetPermissions(channel);
        var bot = user.Guild.CurrentUser.GetPermissions(channel);
        return member.ViewChannel && member.ReadMessageHistory && bot.ViewChannel && bot.ReadMessageHistory;
    }
    public static bool Home(FeaturePolicy p, ServerIntegrations s, SocketGuildUser u) => Home(p, s, ((IGuildUser)u).RoleIds, FeatureAccessService.IsAdmin(u), (slot, id) => Visible(u, slot, id));
    public static bool Social(FeaturePolicy p, ServerIntegrations s, SocketGuildUser u) => Social(p, s, ((IGuildUser)u).RoleIds, FeatureAccessService.IsAdmin(u), (slot, id) => Visible(u, slot, id));
    public static bool Events(FeaturePolicy p, ServerIntegrations s, SocketGuildUser u) => Events(p, s, ((IGuildUser)u).RoleIds, FeatureAccessService.IsAdmin(u), (slot, id) => Visible(u, slot, id));
    // Potential combinations of role IDs, not actual membership or channel visibility.
    public static CommandAudience Audience(string name, FeaturePolicy p, ServerIntegrations s, Func<IntegrationSlot, ulong, bool>? mapped = null)
    {
        mapped ??= (_, id) => id != 0;
        var roles = Enum.GetValues<Feature>().SelectMany(f => p.Rule(f).RoleIds).Distinct().ToArray();
        bool Allowed(bool admin)
        {
            bool F(Feature f) => Open(p, f, admin ? Array.Empty<ulong>() : roles, admin);
            bool AnyForum() => Forums.Any(x => s.Get(x) != 0 && mapped(x, s.Get(x)));
            return name switch
            {
                "autothread" or "administracja" or "uprawnienia" or "pytaniednia" => admin,
                "prywatnosc" or "moje-dane" => true,
                "oaza" or "pomoc" => Home(p, s, admin ? Array.Empty<ulong>() : roles, admin, mapped),
                "spolecznosc" => Social(p, s, admin ? Array.Empty<ulong>() : roles, admin, mapped),
                "biblioteczka" or "ksiazki" or "import-goodreads" or "eksport-biblioteczki" => F(Feature.Library),
                "szukaj-ksiazki" => F(Feature.Library) || F(Feature.BookClub),
                "przypomnienia" or "przypomnienie" => F(Feature.Reminders),
                "klub" or "klub-komendy" => F(Feature.BookClub),
                "profil" => F(Feature.ReaderProfile),
                "buddyread" => F(Feature.BuddyRead),
                "bingo" => F(Feature.Bingo),
                "wyzwania" => F(Feature.Challenges),
                "konkursy" => F(Feature.LiteraryContests),
                "statystyki-oazy" => F(Feature.CommunityStatistics),
                "losuj-ksiazke" => F(Feature.RandomTbr),
                PanelFeature.LinkMessageCommand => F(Feature.Library) && s.Club.AuthorBookLinks && AnyForum(),
                PanelFeature.LinkReferenceMessageCommand => F(Feature.Library) && s.Club.AuthorBookLinks && ServerIntegrationRules.Definitions.Any(d => BookDiscussionRules.IsReferenceSlot(d.Slot) && s.Get(d.Slot) != 0 && mapped(d.Slot, s.Get(d.Slot))),
                PanelFeature.ViewBookMessageCommand => F(Feature.Library) && s.Club.PostLibraryShortcut && AnyForum(),
                PanelFeature.PublishPostCardCommand => F(Feature.Library) && s.Club.ThreadBookCards && AnyForum(),
                _ => false
            };
        }
        return Allowed(false) ? CommandAudience.Members : Allowed(true) ? CommandAudience.Administration : CommandAudience.Hidden;
    }
    public static OptionRequirements Requirements(ClubOption o)
    {
        Feature[] features = o switch
        {
            ClubOption.CandidateCards or ClubOption.MeetingPoll or ClubOption.MonthlyCard or ClubOption.AutoRefreshCard or ClubOption.WinnerCooldown or ClubOption.ProposalLimit or ClubOption.ClubDm or ClubOption.NativeVoiceEvent or ClubOption.MeetingAnnouncements or ClubOption.MeetingReminderMinutes or ClubOption.ReadingArchive or ClubOption.AutoArchiveReading or ClubOption.PublishArchive => [Feature.BookClub],
            ClubOption.LinkedDiscovery or ClubOption.AuthorBookLinks or ClubOption.PostLibraryShortcut or ClubOption.ShelfDiscussionDiscovery or ClubOption.ThreadBookCards or ClubOption.NextReadVoting or ClubOption.JournalSharing => [Feature.Library],
            ClubOption.ReaderCards or ClubOption.ReaderDirectory => [Feature.ReaderProfile],
            ClubOption.CommonReadingDiscovery => [Feature.ReaderProfile, Feature.Library],
            ClubOption.ReadingTrends => [Feature.CommunityStatistics],
            ClubOption.AdvancedBingo => [Feature.Bingo],
            ClubOption.AdvancedChallenges => [Feature.Challenges],
            _ => []
        };
        ClubOption[] options = o switch
        {
            ClubOption.AutoRefreshCard => [ClubOption.MonthlyCard],
            ClubOption.AutoArchiveReading or ClubOption.PublishArchive => [ClubOption.ReadingArchive],
            _ => []
        };
        IntegrationSlot[] channels = o switch
        {
            ClubOption.MonthlyCard or ClubOption.AutoRefreshCard => [IntegrationSlot.ClubCurrentBook],
            ClubOption.PublishArchive => [IntegrationSlot.ClubArchive],
            ClubOption.NativeVoiceEvent => [IntegrationSlot.ClubVoice],
            ClubOption.MeetingAnnouncements or ClubOption.MeetingReminderMinutes => [IntegrationSlot.ClubAnnouncements],
            ClubOption.NextReadVoting => [IntegrationSlot.NextRead],
            ClubOption.JournalSharing => [IntegrationSlot.BookJournal],
            ClubOption.ReadingSessions => [IntegrationSlot.ReadingSessionAnnouncements, IntegrationSlot.ReadingSessionChat],
            _ => []
        };
        return new(features, options, channels, o is ClubOption.LinkedDiscovery or ClubOption.AuthorBookLinks or ClubOption.PostLibraryShortcut or ClubOption.ShelfDiscussionDiscovery or ClubOption.ThreadBookCards,
            o is ClubOption.MeetingAnnouncements or ClubOption.MeetingReminderMinutes);
    }
    private static string OptionLabel(ClubOption o) => ClubOptions.Definitions.Single(x => x.Option == o).Label;
    public static string RequirementText(ClubOption o)
    {
        var r = Requirements(o);
        var all = r.Features.Select(FeatureAccessService.Label).Concat(r.Options.Select(OptionLabel)).Concat(r.Channels.Select(x => ServerIntegrationRules.Definition(x).Label)).ToList();
        if (r.AnyBookForum)
            all.Add("co najmniej jedno forum książkowe");
        if (o == ClubOption.CommunityPlaceLinks)
            all.Add("co najmniej jedno dostępne miejsce");
        if (o == ClubOption.ReadingChronicle)
            all.Add("co najmniej jedno źródło kroniki");
        if (r.Meeting)
            all.Add("istniejące wydarzenie klubowe");
        return all.Count == 0 ? "—" : string.Join("; ", all);
    }
    public static string OptionStatus(FeaturePolicy p, ServerIntegrations s, ClubOption o, Func<IntegrationSlot, ulong, bool>? ready = null)
    {
        ready ??= (_, id) => id != 0;
        var r = Requirements(o);
        var problems = new List<string>();
        var definition = ClubOptions.Definitions.Single(x => x.Option == o);
        if (!definition.Numeric && s.Club.Value(o) == "0" || o == ClubOption.MeetingReminderMinutes && s.Club.MeetingReminderMinutes == 0)
            return "Wyłączone";
        foreach (var f in r.Features)
            if (Disabled(p, f))
                problems.Add("wyłączone: " + FeatureAccessService.Label(f));
        foreach (var parent in r.Options)
            if (s.Club.Value(parent) == "0")
                problems.Add("włącz: " + OptionLabel(parent));
        if (problems.Count > 0)
            return "Zablokowane — " + string.Join("; ", problems);
        foreach (var c in r.Channels)
            if (s.Get(c) == 0 || !ready(c, s.Get(c)))
                problems.Add("sprawdź: " + ServerIntegrationRules.Definition(c).Label);
        if (r.AnyBookForum && !Forums.Any(x => s.Get(x) != 0 && ready(x, s.Get(x))))
            problems.Add("brak dostępnego forum książkowego");
        if (o == ClubOption.CommunityPlaceLinks && !Places(p, s, [], true, ready))
            problems.Add("brak dostępnych miejsc");
        if (o == ClubOption.ReadingChronicle && !Chronicle(p, s, [], true, ready))
            problems.Add("brak dostępnych źródeł kroniki");
        if (problems.Count > 0)
            return "Niekompletne — " + string.Join("; ", problems);
        return r.Meeting ? "Skonfigurowane — wymaga wydarzenia" : "Skonfigurowane";
    }
}
