using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Features.BookClub;
public sealed class PersonalDataTests
{
    [Fact]
    public void FullErasePreservesOtherParticipantsAndArchivedCounts()
    {
        var d = new CommunityData { Phase = ClubPhase.Reading, CurrentClubBook = new(5, 1, "Title", "Author") };
        var now = DateTimeOffset.UtcNow;
        d.Books.AddRange([new(1, 1, "Private", "A", 100, now), new(2, 2, "Other", "B", 200, now)]);
        d.ReadingGoals["1:2026"] = 20;
        d.ReadingGoals["2:2026"] = 10;
        d.Reminders.AddRange([new(1, 1, 0, now, "private"), new(2, 2, 0, now, "other"), new(3, 1, 123, now, "group")]);
        d.Proposals.Add(new(5, 1, "Title", "Author"));
        d.Votes[1] = 5;
        d.Votes[2] = 5;
        d.ClubHistory.Add(new("Round", now, [new(5, 1, "Title", "Author")], new() { { 5, 2 } }));
        d.ClubSubscribers.Add(1);
        d.ClubPending[1] = new("round", 1, 0, now);
        d.Social.Profiles[1] = new(true, true, true, "bio");
        d.Social.Profiles[2] = new();
        d.Social.Buddies.Add(new(8, 1, "Book", "Author", 123));
        d.Social.BuddyMembers.AddRange([new(8, 1, 50), new(8, 2, 75)]);
        d.Social.Challenges.Add(new(9, 1, "Group", true, false, 10, new(2026, 1, 1), new(2026, 12, 31)));
        d.Social.ChallengeMembers.AddRange([new(9, 1), new(9, 2)]);
        d.Social.BingoEntries.Add(new(3, 1, 0, 1, "Private", "A", null));
        d.Social.BingoEntries.Add(new(3, 2, 0, 2, "Other", "B", null));
        PersonalDataRules.Erase(d, 1, PersonalDataCategories.All);
        Assert.Equal(2UL, Assert.Single(d.Books).Owner);
        Assert.Equal(2UL, Assert.Single(d.Reminders).Owner);
        Assert.Equal(2UL, d.Social.Buddies.Single().Owner);
        Assert.Equal(75, d.Social.BuddyMembers.Single().Progress);
        Assert.Equal(2UL, d.Social.Challenges.Single().Owner);
        Assert.Equal(2UL, d.Social.ChallengeMembers.Single().User);
        Assert.Equal(0UL, d.CurrentClubBook!.Owner);
        Assert.Equal(0UL, d.ClubHistory.Single().Proposals.Single().Owner);
        Assert.Equal(2, d.ClubHistory.Single().Counts[5]);
        Assert.Equal(5, d.Votes[2]);
        Assert.False(d.Votes.ContainsKey(1));
        Assert.False(d.Social.Profiles.ContainsKey(1));
        Assert.Equal(2UL, d.Social.BingoEntries.Single().Owner);
        Assert.Empty(d.ClubPending);
        Assert.False(d.ReadingGoals.ContainsKey("1:2026"));
        Assert.Equal(10, d.ReadingGoals["2:2026"]);
        Assert.Equal(0, PersonalDataRules.Erase(d, 1, PersonalDataCategories.All));
    }
    [Fact]
    public void SelectiveLibraryEraseDoesNotRemoveRemindersOrProfile()
    {
        var d = new CommunityData();
        var now = DateTimeOffset.UtcNow;
        d.Books.Add(new(1, 1, "Book", "Author", 10, now));
        d.Reminders.Add(new(2, 1, 0, now, "reminder"));
        d.Social.Profiles[1] = new();
        PersonalDataRules.Erase(d, 1, PersonalDataCategories.Library);
        Assert.Empty(d.Books);
        Assert.Single(d.Reminders);
        Assert.Single(d.Social.Profiles);
        Assert.Throws<ArgumentException>(() => PersonalDataRules.Erase(d, 0, PersonalDataCategories.All));
    }
}
