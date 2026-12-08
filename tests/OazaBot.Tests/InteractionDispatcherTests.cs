using Microsoft.Extensions.Logging.Abstractions;
using OazaBot.Infrastructure;
using Xunit;

public sealed class InteractionDispatcherTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task AdmissionReturnsWithoutWaitingForHandlerAndDrainWaitsForCompletion()
    {
        var dispatcher = new InteractionDispatcher(NullLogger<InteractionDispatcher>.Instance);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var messages = new List<string>();
        var admission = dispatcher.DispatchCoreAsync(1, 7, async () =>
        {
            started.SetResult();
            await finish.Task;
        }, () => true, message =>
        {
            messages.Add(message);
            return Task.CompletedTask;
        });

        try
        {
            Assert.True(admission.IsCompletedSuccessfully);
            await started.Task.WaitAsync(Timeout);
            var drain = dispatcher.DrainAsync(Timeout);
            Assert.False(drain.IsCompleted);
            Assert.Null(dispatcher.PersonalOperations.TryErase(7));

            await dispatcher.DispatchCoreAsync(2, 8, () => throw new InvalidOperationException("Must not run during shutdown"), () => true, message =>
            {
                messages.Add(message);
                return Task.CompletedTask;
            });

            Assert.Contains("restartowany", Assert.Single(messages));
            finish.SetResult();
            await drain;
            using var erasure = dispatcher.PersonalOperations.TryErase(7);
            Assert.NotNull(erasure);
        }
        finally
        {
            finish.TrySetResult();
            await dispatcher.DrainAsync(Timeout);
        }
    }

    [Fact]
    public async Task TimeoutDoesNotReleaseActiveLeaseOrReopenAdmission()
    {
        var dispatcher = new InteractionDispatcher(NullLogger<InteractionDispatcher>.Instance);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await dispatcher.DispatchCoreAsync(1, 7, () => finish.Task, () => true, _ => Task.CompletedTask);

        try
        {
            await dispatcher.DrainAsync(TimeSpan.Zero);
            Assert.Null(dispatcher.PersonalOperations.TryErase(7));

            string? rejection = null;
            await dispatcher.DispatchCoreAsync(2, 8, () => throw new InvalidOperationException("Must not run after drain timeout"), () => true, message =>
            {
                rejection = message;
                return Task.CompletedTask;
            });
            Assert.NotNull(rejection);
            Assert.Contains("restartowany", rejection);
        }
        finally
        {
            finish.TrySetResult();
            await dispatcher.DrainAsync(Timeout);
        }

        using var erasure = dispatcher.PersonalOperations.TryErase(7);
        Assert.NotNull(erasure);
    }

    [Fact]
    public async Task FailedHandlerIsAcknowledgedAndReleasesItsPersonalLease()
    {
        var dispatcher = new InteractionDispatcher(NullLogger<InteractionDispatcher>.Instance);
        var messages = new List<string>();
        await dispatcher.DispatchCoreAsync(1, 7, () => throw new InvalidOperationException("Synthetic failure"), () => false, message =>
        {
            messages.Add(message);
            return Task.CompletedTask;
        });

        await dispatcher.DrainAsync(Timeout);

        Assert.Contains("Nie udało", Assert.Single(messages));
        using var erasure = dispatcher.PersonalOperations.TryErase(7);
        Assert.NotNull(erasure);
    }

    [Fact]
    public async Task DuplicateAndPerOwnerLimitRemainEffective()
    {
        var dispatcher = new InteractionDispatcher(NullLogger<InteractionDispatcher>.Instance);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var messages = new List<string>();
        int ran = 0;
        Task Handler()
        {
            Interlocked.Increment(ref ran);
            return finish.Task;
        }
        Task Reject(string message)
        {
            messages.Add(message);
            return Task.CompletedTask;
        }

        try
        {
            await dispatcher.DispatchCoreAsync(1, 7, Handler, () => true, Reject);
            await dispatcher.DispatchCoreAsync(1, 7, Handler, () => true, Reject);
            await dispatcher.DispatchCoreAsync(2, 7, Handler, () => true, Reject);
            await dispatcher.DispatchCoreAsync(3, 7, Handler, () => true, Reject);
            Assert.Contains("Za dużo", Assert.Single(messages));
        }
        finally
        {
            finish.TrySetResult();
            await dispatcher.DrainAsync(Timeout);
        }

        Assert.Equal(2, ran);
        using var erasure = dispatcher.PersonalOperations.TryErase(7);
        Assert.NotNull(erasure);
    }
}
