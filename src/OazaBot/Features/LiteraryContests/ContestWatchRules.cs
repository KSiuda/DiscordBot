using OazaBot.Infrastructure;

namespace OazaBot.Features.LiteraryContests;

internal static class ContestWatchRules
{
    public static bool Matches(LiteraryContest entry, string filter, DateOnly today) =>
        (filter == "all" || entry.Category.Contains(filter, StringComparison.OrdinalIgnoreCase)) &&
        entry.Deadline >= today && (entry.Start is null || entry.Start <= today);

    public static string[] Baseline(IEnumerable<LiteraryContest> entries, string filter, DateOnly today) =>
        entries.Where(entry => Matches(entry, filter, today)).Select(entry => entry.Id).Distinct().ToArray();

    public static LiteraryContest[] Fresh(IEnumerable<LiteraryContest> entries, ContestWatch watch, DateOnly today)
    {
        var seen = watch.Seen.ToHashSet(StringComparer.Ordinal);
        return entries.Where(entry => Matches(entry, watch.Filter, today) && !seen.Contains(entry.Id)).Take(8).ToArray();
    }

    public static bool MarkSeen(SocialData data, string revision, IEnumerable<LiteraryContest> entries)
    {
        var current = data.ContestWatch;
        if (current?.Revision != revision)
            return false;
        data.ContestWatch = current with
        {
            Seen = current.Seen.Concat(entries.Select(entry => entry.Id)).Distinct().TakeLast(10000).ToArray()
        };
        return true;
    }
}
