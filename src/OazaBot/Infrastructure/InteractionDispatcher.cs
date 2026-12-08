using System.Diagnostics;
using System.Diagnostics.Metrics;
using Discord.WebSocket;
namespace OazaBot.Infrastructure;

// Admission is nonblocking: never place an unacknowledged Discord interaction in a long queue.
public sealed class InteractionDispatcher(ILogger<InteractionDispatcher> logger)
{
    private readonly object _gate = new();
    public PersonalOperationGate PersonalOperations { get; } = new();
    private readonly Dictionary<ulong, (int Active, int Count, long Window)> _users = new();
    private readonly Dictionary<ulong, long> _seen = new();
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
        var now = Environment.TickCount64;
        var owner = interaction.User.Id;
        var slots = external ? _external : _normal;
        string? rejection = null;
        IDisposable? personalLease = null;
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
            if (_seen.ContainsKey(interaction.Id))
                return Task.CompletedTask;
            if (_stopping)
                rejection = "Bot jest chwilowo restartowany. Spróbuj ponownie.";
            else if (_seen.Count >= 50_000)
                rejection = "Bot jest chwilowo zajęty. Spróbuj ponownie.";
            else
            {
                _seen[interaction.Id] = now;
                var state = _users.GetValueOrDefault(owner);
                if (state.Window == 0 || now - state.Window >= 10_000)
                    state = (state.Active, 0, now);
                if (state.Active >= 2 || state.Count >= 15)
                    rejection = "Za dużo operacji naraz. Spróbuj za kilka sekund.";
                else if (!slots.Wait(0))
                    rejection = "Bot jest chwilowo zajęty. Spróbuj ponownie za kilka sekund.";
                else if ((personalLease = PersonalOperations.TryEnter(owner)) is null)
                {
                    slots.Release();
                    rejection = "Trwa usuwanie Twoich danych. Spróbuj ponownie po zakończeniu.";
                }
                else
                {
                    _users[owner] = (state.Active + 1, state.Count + 1, state.Window);
                    Interlocked.Increment(ref _active);
                }
            }
        }
        if (rejection is not null)
        {
            Interlocked.Increment(ref _rejected);
            Rejected.Add(1);
            return RejectAsync(interaction, rejection);
        }
        InteractionTelemetry.Start(interaction);
        Interlocked.Increment(ref _accepted);
        Accepted.Add(1);
        // Bounded by admission above. The gateway callback returns without waiting for application work.
        _ = Task.Run(async () =>
        {
            var start = Stopwatch.GetTimestamp();
            try
            {
                await handler();
                if (!interaction.HasResponded)
                {
                    Interlocked.Increment(ref _failed);
                    Failed.Add(1);
                }
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _failed);
                Failed.Add(1);
                logger.LogWarning(ex, "Unhandled interaction failure");
                if (!interaction.HasResponded)
                    await RejectAsync(interaction, "Nie udało się wykonać operacji.");
            }
            finally
            {
                Duration.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Interlocked.Increment(ref _completed);
                Interlocked.Exchange(ref _lastCompleted, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                personalLease!.Dispose();
                Interlocked.Decrement(ref _active);
                lock (_gate)
                {
                    var state = _users[owner];
                    _users[owner] = (state.Active - 1, state.Count, state.Window);
                    slots.Release();
                }
            }
        });
        return Task.CompletedTask;
    }
    public async Task DrainAsync(TimeSpan timeout)
    {
        lock (_gate)
            _stopping = true;
        var start = Stopwatch.GetTimestamp();
        while (Volatile.Read(ref _active) > 0 && Stopwatch.GetElapsedTime(start) < timeout)
            await Task.Delay(50);
        if (Volatile.Read(ref _active) > 0)
            logger.LogWarning("Interaction drain timed out with {Active} operations", Volatile.Read(ref _active));
    }
    private async Task RejectAsync(SocketInteraction interaction, string message)
    {
        try
        {
            if (!interaction.HasResponded)
                await interaction.RespondAsync(message, ephemeral: interaction.GuildId is not null);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Could not acknowledge rejected interaction"); }
    }
}
