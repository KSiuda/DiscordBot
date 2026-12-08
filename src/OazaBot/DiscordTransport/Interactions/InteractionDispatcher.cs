using System.Diagnostics;
using System.Diagnostics.Metrics;
using Discord;
using Discord.WebSocket;
using OazaBot.Infrastructure;

namespace OazaBot.DiscordTransport.Interactions;

// Admission is nonblocking: never place an unacknowledged Discord interaction in a long queue.
public sealed class InteractionDispatcher(ILogger<InteractionDispatcher> logger)
{
    private readonly object _gate = new();
    public PersonalOperationGate PersonalOperations { get; } = new();
    private readonly Dictionary<ulong, (int Active, int Count, long Window)> _users = new();
    private readonly Dictionary<ulong, long> _seen = new();
    private readonly Dictionary<ulong, Task> _running = new();
    private readonly SemaphoreSlim _normal = new(128, 128), _external = new(16, 16);
    private long _nextCleanup;
    private bool _stopping;
    private static readonly Meter Meter = new("OazaBot.Interactions", "0.4");
    private static readonly Counter<long> Accepted = Meter.CreateCounter<long>("oaza.interaction.accepted");
    private static readonly Counter<long> Rejected = Meter.CreateCounter<long>("oaza.interaction.rejected");
    private static readonly Counter<long> Failed = Meter.CreateCounter<long>("oaza.interaction.failed");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("oaza.interaction.duration", "ms");

    private long _accepted, _rejected, _failed, _completed;
    private int _active;
    private long _lastCompleted;

    public object Snapshot() => new { accepted = Interlocked.Read(ref _accepted), rejected = Interlocked.Read(ref _rejected), failed = Interlocked.Read(ref _failed), completed = Interlocked.Read(ref _completed), active = Volatile.Read(ref _active), lastCompletedUnixMs = Interlocked.Read(ref _lastCompleted) };

    public Task DispatchAsync(SocketInteraction interaction, Func<Task> handler, bool external = false)
    {
        InteractionTelemetry.Start(interaction);
        return DispatchCoreAsync(
            interaction.Id,
            interaction.User.Id,
            handler,
            () => interaction.HasResponded,
            message => RejectAsync(interaction, message),
            message => interaction.FollowupAsync(message, ephemeral: interaction.GuildId is not null, allowedMentions: AllowedMentions.None),
            external);
    }

    internal Task DispatchCoreAsync(ulong interactionId, ulong owner, Func<Task> handler, Func<bool> hasResponded, Func<string, Task> reject, Func<string, Task> followup, bool external = false)
    {
        var now = Environment.TickCount64;
        var slots = external ? _external : _normal;
        string? rejection;

        lock (_gate)
        {
            if (now >= _nextCleanup)
            {
                foreach (var k in _seen.Where(x => now - x.Value > 900_000).Select(x => x.Key).ToArray())
                    _seen.Remove(k);
                foreach (var k in _users.Where(x => x.Value.Active == 0 && now - x.Value.Window > 60_000).Select(x => x.Key).ToArray())
                    _users.Remove(k);
                _nextCleanup = now + 15_000;
            }
            if (_running.ContainsKey(interactionId) || _seen.ContainsKey(interactionId))
                return Task.CompletedTask;
            if (_stopping)
                rejection = "Bot jest chwilowo restartowany. Spróbuj ponownie.";
            else if (_seen.Count >= 50_000)
                rejection = "Bot jest chwilowo zajęty. Spróbuj ponownie.";
            else
            {
                _seen[interactionId] = now;
                var state = _users.GetValueOrDefault(owner);
                if (state.Window == 0 || now - state.Window >= 10_000)
                    state = (state.Active, 0, now);
                if (state.Active >= 2 || state.Count >= 15)
                    rejection = "Za dużo operacji naraz. Spróbuj za kilka sekund.";
                else if (!slots.Wait(0))
                    rejection = "Bot jest chwilowo zajęty. Spróbuj ponownie za kilka sekund.";
                else if (PersonalOperations.TryEnter(owner) is not { } personalLease)
                {
                    slots.Release();
                    rejection = "Trwa usuwanie Twoich danych. Spróbuj ponownie po zakończeniu.";
                }
                else
                {
                    _users[owner] = (state.Active + 1, state.Count + 1, state.Window);
                    Interlocked.Increment(ref _active);
                    Interlocked.Increment(ref _accepted);

                    // Register before releasing the admission lock. Completion takes
                    // the same lock, so shutdown cannot miss an accepted operation.
                    var work = Task.Run(() => ExecuteAsync(interactionId, owner, slots, personalLease, handler, hasResponded, reject, followup));
                    _running.Add(interactionId, work);
                    _ = work.ContinueWith(task => logger.LogError(task.Exception, "Interaction task terminated unexpectedly"),
                        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    return Task.CompletedTask;
                }
            }
        }

        Interlocked.Increment(ref _rejected);
        Rejected.Add(1);
        return reject(rejection);
    }

    private async Task ExecuteAsync(ulong interactionId, ulong owner, SemaphoreSlim slots, IDisposable personalLease, Func<Task> handler, Func<bool> hasResponded, Func<string, Task> reject, Func<string, Task> followup)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            Accepted.Add(1);
            await handler();
            if (!hasResponded())
            {
                RecordFailure();
                await NotifyFailureAsync(hasResponded, reject, followup);
            }
        }
        catch (Exception ex)
        {
            RecordFailure();
            logger.LogWarning(ex, "Unhandled interaction failure");
            await NotifyFailureAsync(hasResponded, reject, followup);
        }
        finally
        {
            try
            {
                Duration.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            finally
            {
                lock (_gate)
                {
                    personalLease.Dispose();
                    var state = _users[owner];
                    _users[owner] = (state.Active - 1, state.Count, state.Window);
                    slots.Release();
                    Interlocked.Increment(ref _completed);
                    Interlocked.Exchange(ref _lastCompleted, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    Interlocked.Decrement(ref _active);
                    _running.Remove(interactionId);
                }
            }
        }
    }

    private async Task NotifyFailureAsync(Func<bool> hasResponded, Func<string, Task> respond, Func<string, Task> followup)
    {
        const string message = "Nie udało się potwierdzić wyniku operacji. Sprawdź jej stan przed ponowieniem.";
        try
        {
            // Acknowledged interactions need a follow-up, not a second initial
            // response. Do not retry a failed notification with an unknown outcome.
            if (hasResponded())
                await followup(message);
            else
                await respond(message);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not notify user about interaction failure");
        }
    }

    private void RecordFailure()
    {
        Interlocked.Increment(ref _failed);
        Failed.Add(1);
    }

    public void StopAdmission()
    {
        lock (_gate)
            _stopping = true;
    }

    public async Task DrainAsync(TimeSpan timeout)
    {
        Task[] pending;
        lock (_gate)
        {
            _stopping = true;
            pending = _running.Values.ToArray();
        }

        try
        {
            await Task.WhenAll(pending).WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            // Timeout ends the wait, not the underlying handlers or their leases.
            logger.LogWarning("Interaction drain timed out with {Active} operations", Volatile.Read(ref _active));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Interaction drain observed a failed task");
        }
    }

    private async Task RejectAsync(SocketInteraction interaction, string message)
    {
        try
        {
            if (!interaction.HasResponded)
                await interaction.RespondAsync(message, ephemeral: interaction.GuildId is not null, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not acknowledge rejected interaction");
        }
    }
}
