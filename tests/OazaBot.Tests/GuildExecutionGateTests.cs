using OazaBot.Infrastructure;
using Xunit;

public sealed class GuildExecutionGateTests
{
    [Fact]
    public async Task FinalLeaseCompletesAllDrainWaitersWithoutPolling()
    {
        var gate = new GuildExecutionGate();
        Assert.True(gate.TryStart());
        using var first = gate.TryEnter();
        using var last = gate.TryEnter();
        Assert.NotNull(first);
        Assert.NotNull(last);

        var finish = gate.FinishAsync();
        var secondWaiter = gate.FinishAsync();
        Assert.False(finish.IsCompleted);
        Assert.False(secondWaiter.IsCompleted);
        Assert.False(gate.Accepting);
        Assert.Null(gate.TryEnter());

        first.Dispose();
        first.Dispose();
        Assert.False(finish.IsCompleted);
        Assert.False(gate.TryStart());

        last.Dispose();
        Assert.True(finish.IsCompletedSuccessfully);
        Assert.True(secondWaiter.IsCompletedSuccessfully);
        await Task.WhenAll(finish, secondWaiter);
        Assert.True(gate.Stopped);
        Assert.True(gate.TryStart());
        await gate.FinishAsync();
    }

    [Fact]
    public async Task CancellationDoesNotAbandonDrainOrReopenAdmission()
    {
        var gate = new GuildExecutionGate();
        Assert.True(gate.TryStart());
        var generation = gate.Generation;
        using var lease = gate.TryEnter(generation);
        Assert.NotNull(lease);

        using var cancellation = new CancellationTokenSource();
        var canceledWait = gate.FinishAsync(cancellation.Token);
        var otherWait = gate.FinishAsync();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledWait);
        Assert.False(gate.Accepting);
        Assert.False(gate.Stopped);
        Assert.False(gate.TryStart());
        Assert.False(otherWait.IsCompleted);

        lease.Dispose();
        await otherWait;
        Assert.True(gate.Stopped);
        Assert.True(gate.TryStart());
        Assert.Null(gate.TryEnter(generation));
        await gate.FinishAsync();
    }

    [Fact]
    public async Task StoppingAdmissionAloneDoesNotAllowAnotherWorkerGeneration()
    {
        var gate = new GuildExecutionGate();
        Assert.True(gate.TryStart());
        using var lease = gate.TryEnter();
        Assert.NotNull(lease);

        gate.StopAdmission();
        lease.Dispose();
        Assert.False(gate.Stopped);
        Assert.False(gate.TryStart());

        await gate.FinishAsync();
        Assert.True(gate.Stopped);
        Assert.True(gate.TryStart());
        await gate.FinishAsync();
    }
}
