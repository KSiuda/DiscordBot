using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using OazaBot.Infrastructure;
using Xunit;

public sealed class OperatorRateLimitTests
{
    private static DefaultHttpContext Request(string? address)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = address is null ? null : IPAddress.Parse(address);
        return context;
    }

    [Fact]
    public void ExhaustedLoginBudgetDoesNotBlockAnotherAddress()
    {
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(OperatorDashboard.LoginPartition);
        var first = Request("192.0.2.1");
        for (var i = 0; i < 8; i++)
        {
            using var lease = limiter.AttemptAcquire(first);
            Assert.True(lease.IsAcquired);
        }

        using var exhausted = limiter.AttemptAcquire(first);
        Assert.False(exhausted.IsAcquired);

        using var other = limiter.AttemptAcquire(Request("192.0.2.2"));
        Assert.True(other.IsAcquired);
    }

    [Fact]
    public void MappedIpv4AndForwardingHeadersCannotChangeLoginPartition()
    {
        var context = Request("192.0.2.1");
        context.Request.Headers["X-Forwarded-For"] = "198.51.100.1";
        var mapped = Request("::ffff:192.0.2.1");

        Assert.Equal("192.0.2.1", OperatorDashboard.LoginPartition(context).PartitionKey);
        Assert.Equal(OperatorDashboard.LoginPartition(context).PartitionKey, OperatorDashboard.LoginPartition(mapped).PartitionKey);
    }

    [Fact]
    public void MissingRemoteAddressUsesSharedFallbackRatherThanUntrustedHeaders()
    {
        var first = Request(null);
        first.Request.Headers["X-Forwarded-For"] = "192.0.2.1";
        var second = Request(null);
        second.Request.Headers["X-Forwarded-For"] = "192.0.2.2";

        Assert.Equal("unknown", OperatorDashboard.LoginPartition(first).PartitionKey);
        Assert.Equal(OperatorDashboard.LoginPartition(first).PartitionKey, OperatorDashboard.LoginPartition(second).PartitionKey);
    }
}
