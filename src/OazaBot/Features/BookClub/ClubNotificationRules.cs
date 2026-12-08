using OazaBot.Infrastructure;

namespace OazaBot.Features.BookClub;

internal static class ClubNotificationRules
{
    public static bool Enqueue(CommunityData data, string roundId, DateTimeOffset now)
    {
        if (!data.Integrations.Club.ClubDm || !data.VotingOpen || data.RoundId != roundId)
            return false;
        foreach (var owner in data.ClubSubscribers.Where(id => data.ClubNotified.GetValueOrDefault(id) != data.RoundId))
            if (!data.ClubPending.TryGetValue(owner, out var job) || job.RoundId != data.RoundId)
                data.ClubPending[owner] = new(data.RoundId, owner, 0, now);
        return true;
    }

    public static bool CompleteAttempt(CommunityData data, ClubNotification job, bool sent, bool memberMissing, DateTimeOffset now)
    {
        if (data.ClubPending.GetValueOrDefault(job.Owner) != job)
            return false;
        if (sent || memberMissing || job.Attempts >= 2)
        {
            data.ClubPending.Remove(job.Owner);
            data.ClubNotified[job.Owner] = job.RoundId;
        }
        else
            data.ClubPending[job.Owner] = job with
            {
                Attempts = job.Attempts + 1,
                Due = now.AddMinutes(job.Attempts == 0 ? 1 : 5)
            };
        return true;
    }
}
