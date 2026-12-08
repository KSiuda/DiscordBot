using OazaBot.Features.ReadingEvents;
using OazaBot.Features.NextRead;
namespace OazaBot.Infrastructure;

public static class ReleaseAccessRules
{
    public static bool RequiresLibrary(string[] route) => route.Length > 0 && (route[0] is "tbr" or "reroll" or "startbook" or "buddycreate" or "pick" or "pickbook" || route.Length == 3 && route[0] == "privacy" && route[1] == "library" && route[2] == "1");
    public static bool CanViewProfile(ReaderProfile p, bool viewerAccess, bool ownerAccess)
        => p.ShareProfile && viewerAccess && ownerAccess;
    public static bool CanViewShelf(ReaderProfile p, bool viewerProfile, bool ownerProfile, bool viewerLibrary, bool ownerLibrary)
        => CanViewProfile(p, viewerProfile, ownerProfile) && p.ShareLibrary && viewerLibrary && ownerLibrary;
    public static HashSet<ulong> StatisticsOwners(SocialData d, Func<ulong, bool> eligible)
        => d.Profiles.Where(p => p.Key != 0 && p.Value.ShareStats && eligible(p.Key)).Select(p => p.Key).ToHashSet();
    public static bool PollVisible(NextReadPoll p, ulong viewer, DateTimeOffset now)
        => viewer != 0 && (p.Owner == viewer || p.Open(now) || p.Votes.ContainsKey(viewer));
    public static string? SessionId(string text, string? explicitId = null)
    {
        if (explicitId is not null)
            return explicitId;
        const string prefix = " [Czytanka ";
        if (!text.StartsWith("Czytanka: ", StringComparison.Ordinal) || !text.EndsWith(']'))
            return null;
        int k = text.LastIndexOf(prefix, StringComparison.Ordinal);
        if (k < 0)
            return null;
        var id = text[(k + prefix.Length)..^1];
        return Guid.TryParseExact(id, "N", out _) ? id : null;
    }
    public static bool SessionReminderAllowed(ServerIntegrations s, string id, DateTimeOffset now, Func<ulong, bool> visible)
    {
        var r = s.ReadingSessions.SingleOrDefault(x => x.Id == id);
        return r is not null && !r.Cancelled && r.Start > now && ReadingEventRules.SessionMapped(s, r) && visible(r.AnnouncementChannel) && visible(r.ChatChannel);
    }
}
