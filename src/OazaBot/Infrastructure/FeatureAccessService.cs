using Discord;
namespace OazaBot.Infrastructure;

public enum Feature
{
    Library, ReaderProfile, Reminders, BookClub, BuddyRead, Bingo, Challenges, LiteraryContests, CommunityStatistics, RandomTbr
}
public enum AccessMode
{
    Administration, Everyone, Roles, Disabled
}
public sealed record RoleAccessRule(AccessMode Mode, ulong[] RoleIds);
public sealed class FeaturePolicy
{
    public Dictionary<Feature, RoleAccessRule> Rules { get; set; } = new();
    // Legacy persisted fields, read only for migration from the numeric configuration.
    public Dictionary<ulong, int> LevelRoles { get; set; } = new();
    public Dictionary<Feature, int> Minimum { get; set; } = new();
    public ulong ClubRoleId
    {
        get; set;
    }
    public RoleAccessRule Rule(Feature feature)
    {
        if (Rules.TryGetValue(feature, out var rule))
            return rule;
        var threshold = Minimum.GetValueOrDefault(feature, -2);
        if (threshold == -1)
            return new(AccessMode.Disabled, []);
        if (feature == Feature.BookClub)
            return ClubRoleId == 0 ? new(AccessMode.Administration, []) : new(AccessMode.Roles, [ClubRoleId]);
        if (threshold == 0)
            return new(AccessMode.Everyone, []);
        if (threshold < 0)
            return new(AccessMode.Administration, []);
        var ids = LevelRoles.Where(x => x.Key != 0 && x.Value >= threshold).Select(x => x.Key).Distinct().Order().ToArray();
        return ids.Length == 0 ? new(AccessMode.Administration, []) : new(AccessMode.Roles, ids);
    }
    public AccessMode Mode(Feature feature) => Rule(feature).Mode;
    public void MigrateLegacy()
    {
        if (LevelRoles.Count == 0 && Minimum.Count == 0 && ClubRoleId == 0)
            return;
        foreach (var f in Enum.GetValues<Feature>())
            if (!Rules.ContainsKey(f))
                Rules[f] = Rule(f);
        LevelRoles.Clear();
        Minimum.Clear();
        ClubRoleId = 0;
    }
    public void Set(Feature feature, AccessMode mode, IEnumerable<ulong>? roleIds = null)
    {
        if (!Enum.IsDefined(feature) || !Enum.IsDefined(mode) || feature == Feature.BookClub && mode == AccessMode.Everyone)
            throw new ArgumentException("Nieprawidłowa reguła dostępu.");
        var ids = roleIds?.Distinct().Order().ToArray() ?? [];
        if (mode == AccessMode.Roles && (ids.Length is < 1 or > 25 || ids.Contains(0UL)))
            throw new ArgumentException("Wybierz od 1 do 25 ról.");
        if (mode != AccessMode.Roles && ids.Length != 0)
            throw new ArgumentException("Role można przypisać tylko w trybie wybranych ról.");
        MigrateLegacy();
        Rules[feature] = new(mode, ids);
    }
    public FeaturePolicy Snapshot() => new() { Rules = Rules.ToDictionary(x => x.Key, x => x.Value with { RoleIds = [.. x.Value.RoleIds] }), LevelRoles = new(LevelRoles), Minimum = new(Minimum), ClubRoleId = ClubRoleId };
}
public readonly record struct AccessDecision(bool Allowed, string Message);
public readonly record struct OperationAccess(bool Known, Feature? Feature, bool AdminOnly = false);
public static class FeatureAccessService
{
    public static bool IsAdmin(IGuildUser? member) => member?.GuildPermissions.ManageGuild == true;
    public static bool ShowButton(AccessDecision decision, bool admin) => decision.Allowed || admin;
    public static AccessDecision Evaluate(FeaturePolicy policy, Feature feature, IGuildUser member) => Evaluate(policy, feature, member.RoleIds, IsAdmin(member));
    public static AccessDecision Evaluate(FeaturePolicy policy, Feature feature, IReadOnlyCollection<ulong> roles, bool admin = false)
    {
        var rule = policy.Rule(feature);
        if (rule.Mode == AccessMode.Disabled)
            return new(false, "Funkcja wyłączona dla wszystkich.");
        foreach (var parent in FeatureDependencies.Parents(feature))
        {
            var required = Evaluate(policy, parent, roles, admin);
            if (!required.Allowed)
                return new(false, "Wymagana funkcja: " + Label(parent) + ". " + required.Message);
        }
        if (admin)
            return new(true, "");
        return rule.Mode switch
        {
            AccessMode.Everyone when feature != Feature.BookClub => new(true, ""),
            AccessMode.Roles when rule.RoleIds.Any(roles.Contains) => new(true, ""),
            AccessMode.Roles => new(false, "Wymagana jedna z przypisanych ról Discord."),
            _ => new(false, "Funkcja dostępna tylko dla administracji.")
        };
    }
    public static void Require(FeaturePolicy policy, Feature feature, IGuildUser member) => Require(policy, feature, member.RoleIds, IsAdmin(member));
    public static void Require(FeaturePolicy policy, Feature feature, IReadOnlyCollection<ulong> roles, bool admin = false)
    {
        var decision = Evaluate(policy, feature, roles, admin);
        if (!decision.Allowed)
            throw new ArgumentException(decision.Message);
    }
    public static string Label(Feature f) => f switch
    {
        Feature.Library => "Biblioteczka",
        Feature.ReaderProfile => "Profile czytelnicze",
        Feature.Reminders => "Przypomnienia",
        Feature.BookClub => "Klub książki",
        Feature.BuddyRead => "Buddy Read",
        Feature.Bingo => "Bingo",
        Feature.Challenges => "Wyzwania",
        Feature.LiteraryContests => "Konkursy literackie",
        Feature.CommunityStatistics => "Statystyki Oazy",
        Feature.RandomTbr => "Losuj z TBR",
        _ => f.ToString()
    };
    public static OperationAccess CommandAccess(string key) => key switch
    {
        "biblioteczka" or "ksiazki" => new(true, Feature.Library),
        "przypomnienia" or "przypomnienie" => new(true, Feature.Reminders),
        "klub" or "klub-komendy" => new(true, Feature.BookClub),
        "oaza" or "pomoc" => new(true, null),
        "administracja" or "pytaniednia" or "autothread" or "uprawnienia" => new(true, null, true),
        _ => default
    };
    public static Feature? Command(string key) => CommandAccess(key).Feature;
    private static OperationAccess PanelRoute(string route) => route switch
    {
        var r when OptionSections.IsSection(r) => new(true, null, true),
        "books" => new(true, Feature.Library),
        "reminders" => new(true, Feature.Reminders),
        "reminderadmin" => new(true, Feature.Reminders, true),
        "club" => new(true, Feature.BookClub),
        "clubadmin" or "clubround" or "clubmeeting" or "clubarchive" or "clubrecovery" => new(true, Feature.BookClub, true),
        "home" or "help" => new(true, null),
        "admin" or "daily" or "threads" or "integrations" or "integrationlink" or "integrationunlink" or "integrationpostcard" or "cluboptions" => new(true, null, true),
        _ => default
    };
    public static OperationAccess PanelAccess(string id)
    {
        var p = id.Split(':');
        if (p.Length != 4 || p[0] != "panel" || !ulong.TryParse(p[1], out var owner) || owner == 0)
            return default;
        if (p[2] == "vote")
            return new(true, Feature.BookClub);
        if (p[2] is "nav" or "action")
            return PanelRoute(p[3]);
        if (p[2] == "close")
            return new(true, null);
        if (p[2] is not ("modal" or "ux"))
            return default;
        var a = p[3].Split('.');
        if (p[2] == "modal" && a[0] != "ux")
            return a.Length == 2 ? PanelRoute(a[0]) : default;
        if (a[0] == "ux")
            a = a[1..];
        if (a.Length == 0)
            return default;
        return a[0] switch
        {
            "publishpost" or "refchoose" or "refsearch" or "refmanual" or "refselect" or "bookreferences" or "booklinkreference" or "discussionsearch" or "discussions" or "discussionshelf" or "posttbr" or "connectpost" or "disconnectpost" or "shelf" or "books" or "book" or "librarysearch" or "bookdate" or "pastcalendar" or "pastday" or "bookedit" or "bookdone" or "bookremove" or "import" => new(true, Feature.Library),
            "reminders" or "reminder" or "remdetail" or "remedit" or "remdelay" or "rempause" or "remremove" => new(true, Feature.Reminders),
            "proposal" or "archive" or "candidate" or "candidatevote" or "meetingvote" or "meetingclear" => new(true, Feature.BookClub),
            "archiveedit" or "archiveremove" or "archiveremoveok" or "archivepublish" or "meetingchoose" or "meetingcancel" or "meetingcancelok" => new(true, Feature.BookClub, true),
            "current" or "modlist" or "modproposal" or "roundnone" => new(true, Feature.BookClub, true),
            "questions" or "question" or "qedit" or "qremove" or "thread" or "threadedit" or "threadsave" => new(true, null, true),
            "search" when a.Length == 2 && (a[1] is "books" or "club") => PanelRoute(a[1]),
            "confirm" when a.Length == 3 => PanelRoute(a[1]),
            "calendar" or "date" when a.Length >= 2 => a[1] switch
            {
                "reminder" => new(true, Feature.Reminders),
                "group" => new(true, Feature.Reminders, true),
                "daily" => new(true, null, true),
                "event" => new(true, Feature.BookClub, true),
                var mode when mode.StartsWith("reschedule-") => new(true, Feature.Reminders),
                var mode when mode.StartsWith("round-") => new(true, Feature.BookClub, true),
                _ => default
            },
            _ => default
        };
    }
    public static Feature? PanelComponent(string id) => PanelAccess(id).Feature;
    // Delegation is deliberately confined to BookClub operations. Existing module access
    // remains necessary; the organizer role is not a replacement for the club membership role.
    public static bool CanManageClub(FeaturePolicy policy, IReadOnlyCollection<ulong> roles, bool admin, ulong organizerRole)
        => Evaluate(policy, Feature.BookClub, roles, admin).Allowed && (admin || organizerRole != 0 && roles.Contains(organizerRole));
    public static bool CanManageClub(CommunityStore store, IGuildUser member)
        => CanManageClub(store.ReadAccess(), member.RoleIds, IsAdmin(member), store.ReadIntegrations().Get(IntegrationSlot.ClubOrganizerRole));
    // Legacy operations targeting arbitrary channels/events remain server-admin-only until
    // their new configured-channel publishers are implemented.
    public static bool ClubActionRequiresServerAdmin(string action) => action is "karta" or "wyniki" or "dyskusja" or "wydarzenie" or "odzyskaj-karte" or "zwolnij-karte" or "odzyskaj-wydarzenie" or "zwolnij-wydarzenie" or "odlacz-wydarzenie" or "odzyskaj-ogloszenie" or "zwolnij-ogloszenie" or "archiwum-odzyskaj" or "archiwum-zwolnij";
    public static AccessDecision Authorize(FeaturePolicy policy, OperationAccess operation, IReadOnlyCollection<ulong> roles, bool admin, ulong clubOrganizerRole = 0)
    {
        if (!operation.Known)
            return new(false, "Nieznana operacja. Otwórz aktualny panel.");
        if (operation.AdminOnly && !admin && !(operation.Feature == Feature.BookClub && CanManageClub(policy, roles, false, clubOrganizerRole)))
            return new(false, "Brak uprawnień administracyjnych.");
        return operation.Feature is { } f ? Evaluate(policy, f, roles, admin) : new(true, "");
    }
    public static Feature? SocialAction(string[] a)
    {
        if (a.Length == 0)
            throw new ArgumentException("Nieznana operacja.");
        return a[0] switch
        {
            "events" or "sessions" or "sessionopen" or "sessioncreate" or "sessionconfirm" or "sessionchange" or "sessionunrem" or "chronicle" or "home" or "tools" or "activities" or "writers" or "places" or "close" or "privacysettings" or "erase" or "eraseyes" => null,
            "privacy" when a.Length == 3 && a[2] == "0" => null,
            "privacy" when a.Length == 3 && a[1] == "stats" => Feature.CommunityStatistics,
            "directoryconsent" or "commonconsent" or "trendconsent" when a.Length == 2 && a[1] == "0" => null,
            "profile" or "bio" or "reader" or "readerpage" or "privacy" or "cardedit" or "directory" or "directoryread" or "directorypage" or "directoryconsent" or "common" or "commonreader" or "commonpage" or "commonconsent" => Feature.ReaderProfile,
            "buddy" or "buddypage" or "buddycreate" or "buddyselect" or "buddyjoin" or "buddyleave" or "buddyprogress" or "progressvalue" or "buddythread" => Feature.BuddyRead,
            "bingo" or "bingopage" or "bingofilter" or "bingofilterpage" or "boardtemplates" or "boardtemplate" or "boardadvanced" or "boardselect" or "board" or "boardcreate" or "cell" or "clearcell" or "graphic" => Feature.Bingo,
            "challenge" or "challengepage" or "challengefilter" or "challengefilterpage" or "challengeadvanced" or "challengecreate" or "challengeselect" or "challengejoin" or "challengeleave" => Feature.Challenges,
            "contest" or "contestpage" or "contestfilter" or "contestselect" or "contestrem" or "watch" or "unwatch" => Feature.LiteraryContests,
            "stats" or "stat" or "trendsmenu" or "trends" or "trendconsent" => Feature.CommunityStatistics,
            "sessionrem" => Feature.Reminders,
            "journal" or "journalbooks" or "journalgoals" or "journalpick" or "jpub" => Feature.Library,
            "nextlist" or "nextcreate" or "nextpick" or "nextopen" or "nextvote" or "nextwithdraw" or "nextclose" or "nextdelete" or "nextdeleteyes" or "nextstart" => Feature.Library,
            "tbr" or "reroll" or "startbook" => Feature.RandomTbr,
            "pick" or "pickbook" or "confirm" or "confirmed" when a.Length > 1 => a[1] switch { "buddy" => Feature.BuddyRead, "board" or "bingo" => Feature.Bingo, "challenge" => Feature.Challenges, _ => throw new ArgumentException("Nieznana operacja.") },
            _ => throw new ArgumentException("Nieznana operacja.")
        };
    }
}
