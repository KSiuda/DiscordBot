using System.Security.Cryptography;
using System.Text;
using OazaBot.Infrastructure;
using Xunit;
using OazaBot.Web.Operator;
public sealed class OperatorHelpTests
{
    [Fact]
    public void PasswordValidationFailsClosed()
    {
        var password = new string('x', 32);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(password)));
        Assert.True(OperatorDashboard.Verify(hash, password));
        Assert.False(OperatorDashboard.Verify(hash, new string('y', 32)));
        Assert.False(OperatorDashboard.Verify(null, password));
        Assert.False(OperatorDashboard.Verify("bad", password));
    }
    [Fact]
    public void HelpFollowsRoleAccessAndPreservesPrivacy()
    {
        var policy = new FeaturePolicy();
        policy.Set(Feature.Library, AccessMode.Roles, [10]);
        policy.Set(Feature.Bingo, AccessMode.Disabled);
        var regular = BotHelp.Build(policy, [10], false);
        Assert.Contains("/biblioteczka", regular);
        Assert.DoesNotContain("/bingo", regular);
        Assert.DoesNotContain("/klub", regular);
        Assert.Contains("/moje-dane", regular);
        var admin = BotHelp.Build(policy, [], true);
        Assert.Contains("/uprawnienia", admin);
        Assert.Contains("🔒 Bingo", admin);
        Assert.True(admin.Length < 4000);
    }
}
