using Microsoft.Extensions.Logging.Abstractions;
using OazaBot.Infrastructure;
using Xunit;
using OazaBot.DiscordTransport.Interactions;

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
        }, _ => Task.CompletedTask);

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
            }, _ => Task.CompletedTask);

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
        await dispatcher.DispatchCoreAsync(1, 7, () => finish.Task, () => true, _ => Task.CompletedTask, _ => Task.CompletedTask);

        try
        {
            await dispatcher.DrainAsync(TimeSpan.Zero);
            Assert.Null(dispatcher.PersonalOperations.TryErase(7));

            string? rejection = null;
            await dispatcher.DispatchCoreAsync(2, 8, () => throw new InvalidOperationException("Must not run after drain timeout"), () => true, message =>
            {
                rejection = message;
                return Task.CompletedTask;
            }, _ => Task.CompletedTask);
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
        }, _ => Task.CompletedTask);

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
            await dispatcher.DispatchCoreAsync(1, 7, Handler, () => true, Reject, _ => Task.CompletedTask);
            await dispatcher.DispatchCoreAsync(1, 7, Handler, () => true, Reject, _ => Task.CompletedTask);
            await dispatcher.DispatchCoreAsync(2, 7, Handler, () => true, Reject, _ => Task.CompletedTask);
            await dispatcher.DispatchCoreAsync(3, 7, Handler, () => true, Reject, _ => Task.CompletedTask);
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

    [Fact]
    public async Task AcknowledgedHandlerFailureSendsFollowupInsteadOfSecondInitialResponse()
    {
        var dispatcher = new InteractionDispatcher(NullLogger<InteractionDispatcher>.Instance);
        var initial = new List<string>();
        var followups = new List<string>();

        await dispatcher.DispatchCoreAsync(1, 7, () => throw new InvalidOperationException("private synthetic exception"), () => true,
            message =>
            {
                initial.Add(message);
                return Task.CompletedTask;
            },
            message =>
            {
                followups.Add(message);
                return Task.CompletedTask;
            });

        await dispatcher.DrainAsync(Timeout);

        Assert.Empty(initial);
        var feedback = Assert.Single(followups);
        Assert.Contains("Sprawdź jej stan", feedback);
        Assert.DoesNotContain("private synthetic exception", feedback);
        using var erasure = dispatcher.PersonalOperations.TryErase(7);
        Assert.NotNull(erasure);
    }

    [Fact]
    public async Task UnacknowledgedHandlerReturnGetsFallbackResponse()
    {
        var dispatcher = new InteractionDispatcher(NullLogger<InteractionDispatcher>.Instance);
        var initial = new List<string>();
        await dispatcher.DispatchCoreAsync(1, 7, () => Task.CompletedTask, () => false,
            message =>
            {
                initial.Add(message);
                return Task.CompletedTask;
            },
            _ => throw new InvalidOperationException("Unexpected follow-up"));

        await dispatcher.DrainAsync(Timeout);

        Assert.Contains("Nie udało", Assert.Single(initial));
    }

    [Fact]
    public async Task FailedFollowupDoesNotRetryOrPreventLeaseCleanup()
    {
        var dispatcher = new InteractionDispatcher(NullLogger<InteractionDispatcher>.Instance);
        int initial = 0;
        int followups = 0;
        await dispatcher.DispatchCoreAsync(1, 7, () => throw new InvalidOperationException("Synthetic failure"), () => true,
            _ =>
            {
                Interlocked.Increment(ref initial);
                return Task.CompletedTask;
            },
            _ =>
            {
                Interlocked.Increment(ref followups);
                throw new IOException("Unknown send outcome");
            });

        await dispatcher.DrainAsync(Timeout);

        Assert.Equal(0, initial);
        Assert.Equal(1, followups);
        using var erasure = dispatcher.PersonalOperations.TryErase(7);
        Assert.NotNull(erasure);
    }

    [Fact]
    public async Task SuccessfulAcknowledgedHandlerDoesNotSendFallback()
    {
        var dispatcher = new InteractionDispatcher(NullLogger<InteractionDispatcher>.Instance);
        int notifications = 0;
        Task Notify(string _)
        {
            Interlocked.Increment(ref notifications);
            return Task.CompletedTask;
        }

        await dispatcher.DispatchCoreAsync(1, 7, () => Task.CompletedTask, () => true, Notify, Notify);
        await dispatcher.DrainAsync(Timeout);

        Assert.Equal(0, notifications);
    }
}
