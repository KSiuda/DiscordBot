using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using Discord.WebSocket;
namespace OazaBot.DiscordTransport.Interactions;

public static class InteractionTelemetry
{
    private sealed class Entry
    {
        public long Started = Stopwatch.GetTimestamp(); public int Recorded;
    }
    private static readonly ConditionalWeakTable<SocketInteraction, Entry> Starts = new();
    private static readonly Meter Meter = new("OazaBot.InteractionAck", "0.4");
    private static readonly Histogram<double> Ack = Meter.CreateHistogram<double>("oaza.interaction.deferred_ack", "ms");
    private static readonly object Gate = new();
    private static readonly Queue<double> Recent = new();
    private static long _total;
    public static void Start(SocketInteraction interaction) => Starts.GetValue(interaction, _ => new());
    // Measured when the actual Discord defer request completes, not when business work finishes.
    public static async Task ObserveAsync(SocketInteraction interaction, Task request)
    {
        await request;
        if (!Starts.TryGetValue(interaction, out var entry) || Interlocked.Exchange(ref entry.Recorded, 1) != 0)
            return;
        var ms = Stopwatch.GetElapsedTime(entry.Started).TotalMilliseconds;
        Ack.Record(ms);
        lock (Gate)
        {
            Recent.Enqueue(ms);
            if (Recent.Count > 2048)
                Recent.Dequeue();
            _total++;
        }
    }
    public static object Snapshot()
    {
        lock (Gate)
        {
            var sorted = Recent.Order().ToArray();
            double? Quantile(double q) => sorted.Length == 0 ? null : sorted[(int)Math.Ceiling(q * sorted.Length) - 1];
            return new
            {
                samples = sorted.Length,
                total = _total,
                p95Ms = Quantile(.95),
                p99Ms = Quantile(.99)
            };
        }
    }
}
