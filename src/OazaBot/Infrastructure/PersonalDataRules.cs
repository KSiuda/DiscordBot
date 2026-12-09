using System.Globalization;
using OazaBot.Features.BookClub;
using OazaBot.Features.NextRead;
namespace OazaBot.Infrastructure;

[Flags]
public enum PersonalDataCategories
{
    Library = 1, Profile = 2, Reminders = 4, Bingo = 8, Buddy = 16, Challenges = 32, Club = 64,
    All = Library | Profile | Reminders | Bingo | Buddy | Challenges | Club
}
public static class PersonalDataRules
{
    public static void Validate(ulong owner, PersonalDataCategories categories)
    {
        if (owner == 0 || categories == 0 || (categories & ~PersonalDataCategories.All) != 0)
            throw new ArgumentException("Nieprawidłowy zakres usunięcia.");
    }
    public static int Erase(CommunityData d, ulong owner, PersonalDataCategories categories)
    {
        Validate(owner, categories);
        int removed = 0;
        bool Has(PersonalDataCategories c) => categories.HasFlag(c);
        if (Has(PersonalDataCategories.Library))
        {
            removed += d.Books.RemoveAll(b => b.Owner == owner);
            var prefix = owner.ToString(CultureInfo.InvariantCulture) + ":";
            foreach (var key in d.ReadingGoals.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
                if (d.ReadingGoals.Remove(key))
                    removed++;
            // Bingo has copies of book titles and cover references; remove derived personal copies as well.
            removed += d.Social.BingoEntries.RemoveAll(e => e.Owner == owner);
        }
        if (Has(PersonalDataCategories.Reminders))
        {
            // Full erase cancels group schedules authored by this user as well; no anonymous DM/channel delivery.
            removed += d.Reminders.RemoveAll(r => r.Owner == owner && (r.Channel == 0 || categories == PersonalDataCategories.All));
            removed += d.ReminderDeliveries.RemoveAll(r => r.Owner == owner);
        }
        if (Has(PersonalDataCategories.Club))
        {
            if (d.Votes.Remove(owner))
                removed++;
            if (d.MeetingPoll?.Votes.Remove(owner) == true)
                removed++;
            if (d.ClubSubscribers.Remove(owner))
                removed++;
            if (d.ClubNotified.Remove(owner))
                removed++;
            if (d.ClubPending.Remove(owner))
                removed++;
            if (ClubLifecycle.Phase(d) == ClubPhase.Collecting)
            {
                var ids = d.Proposals.Where(p => p.Owner == owner).Select(p => p.Id).ToHashSet();
                removed += d.Proposals.RemoveAll(p => ids.Contains(p.Id));
                foreach (var voter in d.Votes.Where(x => ids.Contains(x.Value)).Select(x => x.Key).ToArray())
                    d.Votes.Remove(voter);
            }
            else
            {
                for (int i = 0; i < d.Proposals.Count; i++)
                    if (d.Proposals[i].Owner == owner)
                    {
                        d.Proposals[i] = d.Proposals[i] with
                        {
                            Owner = 0
                        };
                        removed++;
                    }
            }
            if (d.CurrentClubBook is { } book && book.Owner == owner)
            {
                d.CurrentClubBook = book with
                {
                    Owner = 0
                };
                removed++;
            }
            foreach (var round in d.ClubHistory)
                for (int i = 0; i < round.Proposals.Count; i++)
                    if (round.Proposals[i].Owner == owner)
                    {
                        round.Proposals[i] = round.Proposals[i] with
                        {
                            Owner = 0
                        };
                        removed++;
                    }
        }
        if (categories.HasFlag(PersonalDataCategories.Library))
            removed += BookDiscussionRules.Erase(d.Integrations, owner);
        removed += EraseSocial(d.Social, owner, categories);
        // Keep operational audit events but remove the direct actor association on a full erase.
        if (categories == PersonalDataCategories.All)
            for (int i = 0; i < d.AccessAudit.Count; i++)
                if (d.AccessAudit[i].Actor == owner)
                {
                    d.AccessAudit[i] = d.AccessAudit[i] with
                    {
                        Actor = 0
                    };
                    removed++;
                }
        return removed;
    }
    public static int EraseSocial(SocialData d, ulong owner, PersonalDataCategories categories)
    {
        Validate(owner, categories);
        int removed = 0;
        if (categories.HasFlag(PersonalDataCategories.Profile) && d.Profiles.Remove(owner))
            removed++;
        if (categories.HasFlag(PersonalDataCategories.Library))
        {
            removed += NextReadRules.Erase(d, owner);
            removed += d.JournalPublications.RemoveAll(x => x.Owner == owner);
        }
        else if (categories.HasFlag(PersonalDataCategories.Challenges))
            removed += d.JournalPublications.RemoveAll(x => x.Owner == owner && x.Key.StartsWith("goal:", StringComparison.Ordinal));
        if (categories.HasFlag(PersonalDataCategories.Bingo))
            removed += d.BingoEntries.RemoveAll(x => x.Owner == owner);
        if (categories.HasFlag(PersonalDataCategories.Buddy))
        {
            removed += d.BuddyMembers.RemoveAll(x => x.User == owner);
            foreach (var group in d.Buddies.Where(x => x.Owner == owner).ToArray())
            {
                var successor = d.BuddyMembers.Where(x => x.Group == group.Id).Select(x => x.User).Where(id => id != 0).Order().FirstOrDefault();
                if (successor == 0)
                    d.Buddies.RemoveAll(x => x.Id == group.Id);
                else
                    d.Buddies[d.Buddies.IndexOf(group)] = group with
                    {
                        Owner = successor
                    };
                removed++;
            }
        }
        if (categories.HasFlag(PersonalDataCategories.Challenges))
        {
            removed += d.ChallengeMembers.RemoveAll(x => x.User == owner);
            foreach (var group in d.Challenges.Where(x => x.Owner == owner).ToArray())
            {
                var successor = group.Group ? d.ChallengeMembers.Where(x => x.Challenge == group.Id).Select(x => x.User).Where(id => id != 0).Order().FirstOrDefault() : 0;
                if (successor == 0)
                {
                    d.Challenges.RemoveAll(x => x.Id == group.Id);
                    d.ChallengeMembers.RemoveAll(x => x.Challenge == group.Id);
                }
                else
                    d.Challenges[d.Challenges.IndexOf(group)] = group with
                    {
                        Owner = successor
                    };
                removed++;
            }
        }
        return removed;
    }
}
