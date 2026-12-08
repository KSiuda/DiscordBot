using System.Text.Json;
using OazaBot.Infrastructure;
using Xunit;
public sealed class PrivacyExportTests
{
    [Fact]
    public void OwnExportDoesNotIncludeOtherReaders()
    {
        var d = new CommunityData();
        d.Social.Profiles[1] = new(Bio: "MY_PROFILE");
        d.Social.Profiles[2] = new(Bio: "OTHER_SECRET");
        d.Reminders.Add(new(1, 1, 0, DateTimeOffset.UtcNow, "MY_REMINDER"));
        d.Reminders.Add(new(2, 2, 0, DateTimeOffset.UtcNow, "OTHER_SECRET"));
        d.Proposals.Add(new(1, 1, "MY_BOOK", "author"));
        d.Proposals.Add(new(2, 2, "OTHER_SECRET", "author"));
        var result = JsonSerializer.Serialize(PrivacyFeature.SelectOwn(d, 1));
        Assert.Contains("MY_PROFILE", result);
        Assert.Contains("MY_REMINDER", result);
        Assert.DoesNotContain("OTHER_SECRET", result);
    }
}
