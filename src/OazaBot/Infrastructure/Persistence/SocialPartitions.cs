using System.Text.Json;
using OazaBot.Features.ReadingEvents;
using OazaBot.Features.NextRead;
namespace OazaBot.Infrastructure.Persistence;

// A stable, independently serialized partition per social aggregate. Bingo entries remain individual rows.
public static class SocialPartitions
{
    private sealed record BuddyPart(List<BuddyGroup> Groups, List<BuddyMember> Members);
    private sealed record ChallengePart(List<ReadingChallenge> Groups, List<ChallengeMember> Members);
    private static string EncodeValue<T>(T value) => JsonSerializer.Serialize(value);
    private static T Read<T>(IReadOnlyDictionary<string, string> parts, string key)
    {
        if (!parts.TryGetValue(key, out var payload))
            throw new InvalidDataException("Missing social partition: " + key);
        return JsonSerializer.Deserialize<T>(payload)!;
    }
    public static Dictionary<string, string> Encode(SocialData data) => new()
    {
        ["profiles"] = EncodeValue(data.Profiles),
        ["buddy"] = EncodeValue(new BuddyPart(data.Buddies, data.BuddyMembers)),
        ["boards"] = EncodeValue(data.Boards),
        ["challenges"] = EncodeValue(new ChallengePart(data.Challenges, data.ChallengeMembers)),
        ["contests"] = EncodeValue(data.ContestWatch),
        ["nextread"] = EncodeValue(data.NextReadPolls),
        ["journal"] = EncodeValue(data.JournalPublications)
    };
    public static SocialData Decode(IReadOnlyDictionary<string, string> parts)
    {
        if (parts.Keys.Any(k => k is not ("profiles" or "buddy" or "boards" or "challenges" or "contests" or "nextread" or "journal")))
            throw new InvalidDataException("Unknown or incomplete social partitions.");
        var buddy = Read<BuddyPart>(parts, "buddy") ?? throw new InvalidDataException("Invalid buddy partition.");
        var challenge = Read<ChallengePart>(parts, "challenges") ?? throw new InvalidDataException("Invalid challenge partition.");
        return new()
        {
            JournalPublications = parts.ContainsKey("journal") ? Read<List<JournalPublication>>(parts, "journal") ?? throw new InvalidDataException("Invalid journal.") : [],
            NextReadPolls = parts.ContainsKey("nextread") ? Read<List<NextReadPoll>>(parts, "nextread") ?? throw new InvalidDataException("Invalid next-read polls.") : [],
            Profiles = Read<Dictionary<ulong, ReaderProfile>>(parts, "profiles") ?? throw new InvalidDataException("Invalid profiles."),
            Buddies = buddy.Groups,
            BuddyMembers = buddy.Members,
            Boards = Read<List<BingoBoard>>(parts, "boards") ?? throw new InvalidDataException("Invalid boards."),
            Challenges = challenge.Groups,
            ChallengeMembers = challenge.Members,
            ContestWatch = Read<ContestWatch?>(parts, "contests")
        };
    }
    public static Dictionary<string, string> Changed(SocialData before, SocialData after)
    {
        var changed = new Dictionary<string, string>();
        if (before.Profiles.Count != after.Profiles.Count || before.Profiles.Any(x => !after.Profiles.TryGetValue(x.Key, out var p) || p != x.Value))
            changed["profiles"] = EncodeValue(after.Profiles);
        if (!before.Buddies.SequenceEqual(after.Buddies) || !before.BuddyMembers.SequenceEqual(after.BuddyMembers))
            changed["buddy"] = EncodeValue(new BuddyPart(after.Buddies, after.BuddyMembers));
        if (!before.Boards.SequenceEqual(after.Boards, new BoardComparer()))
            changed["boards"] = EncodeValue(after.Boards);
        if (!before.Challenges.SequenceEqual(after.Challenges) || !before.ChallengeMembers.SequenceEqual(after.ChallengeMembers))
            changed["challenges"] = EncodeValue(new ChallengePart(after.Challenges, after.ChallengeMembers));
        if (!before.NextReadPolls.SequenceEqual(after.NextReadPolls, new PollComparer()))
            changed["nextread"] = EncodeValue(after.NextReadPolls);
        if (!before.JournalPublications.SequenceEqual(after.JournalPublications))
            changed["journal"] = EncodeValue(after.JournalPublications);
        var a = before.ContestWatch;
        var b = after.ContestWatch;
        if (a is null ? b is not null : b is null || a.Channel != b.Channel || a.Filter != b.Filter || a.Revision != b.Revision || !a.Seen.SequenceEqual(b.Seen))
            changed["contests"] = EncodeValue(b);
        return changed;
    }
    private sealed class PollComparer : IEqualityComparer<NextReadPoll>
    {
        public bool Equals(NextReadPoll? a, NextReadPoll? b) => ReferenceEquals(a, b) || a is not null && b is not null &&
            a.Id == b.Id && a.Owner == b.Owner && a.Channel == b.Channel && a.Deadline == b.Deadline && a.Closed == b.Closed &&
            a.Choices.SequenceEqual(b.Choices) && a.Votes.Count == b.Votes.Count && a.Votes.All(x => b.Votes.TryGetValue(x.Key, out var value) && value == x.Value);
        public int GetHashCode(NextReadPoll obj) => obj.Id;
    }
    private sealed class BoardComparer : IEqualityComparer<BingoBoard>
    {
        public bool Equals(BingoBoard? a, BingoBoard? b) => ReferenceEquals(a, b) || a is not null && b is not null && a.Id == b.Id && a.Name == b.Name && a.Start == b.Start && a.End == b.End && a.Closed == b.Closed && a.Theme == b.Theme && a.Categories.SequenceEqual(b.Categories);
        public int GetHashCode(BingoBoard obj) => obj.Id;
    }
}
