using OazaBot.Features.LiteraryContests;
using Xunit;

public sealed class ContestReminderRulesTests
{
    [Theory]
    [InlineData(2026, 3, 30, 1, 2026, 3, 29, 2)]
    [InlineData(2026, 3, 30, 3, 2026, 3, 27, 1)]
    [InlineData(2026, 10, 26, 7, 2026, 10, 19, 2)]
    [InlineData(2026, 10, 26, 1, 2026, 10, 25, 1)]
    public void DueIsNineInWarsawOnReminderDay(int year, int month, int day, int lead, int expectedYear, int expectedMonth, int expectedDay, int offset)
    {
        var due = ContestReminderRules.Due(new DateOnly(year, month, day), lead);
        Assert.Equal(new DateTimeOffset(expectedYear, expectedMonth, expectedDay, 9, 0, 0, TimeSpan.FromHours(offset)), due);
        Assert.Equal(TimeSpan.FromHours(offset), due.Offset);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(8)]
    public void RejectsUnsupportedLeadTimes(int days) =>
        Assert.Throws<ArgumentException>(() => ContestReminderRules.Due(new DateOnly(2026, 12, 31), days));
}
