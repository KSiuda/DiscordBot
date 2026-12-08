namespace OazaBot.Infrastructure;

// Shared by Discord admission and future operator erasure. Owner-wide, not a global guild lock.
public sealed class PersonalOperationGate
{
    private readonly object _gate = new();
    private readonly Dictionary<ulong, int> _active = new();
    private readonly HashSet<ulong> _erasing = new();
    public IDisposable? TryEnter(ulong owner)
    {
        if (owner == 0)
            throw new ArgumentException("Invalid owner.");
        lock (_gate)
        {
            if (_erasing.Contains(owner))
                return null;
            _active[owner] = _active.GetValueOrDefault(owner) + 1;
            return new Lease(() => { lock (_gate) { if (_active[owner] == 1) _active.Remove(owner); else _active[owner]--; } });
        }
    }
    // A self-service caller already holds one interaction lease. Web calls hold none.
    public IDisposable? TryErase(ulong owner, bool insideInteraction = false)
    {
        if (owner == 0)
            throw new ArgumentException("Invalid owner.");
        lock (_gate)
        {
            if (_erasing.Contains(owner) || _active.GetValueOrDefault(owner) != (insideInteraction ? 1 : 0))
                return null;
            _erasing.Add(owner);
            return new Lease(() => { lock (_gate) _erasing.Remove(owner); });
        }
    }
    private sealed class Lease(Action release) : IDisposable
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
    public static bool IsAfterCutoff(ulong? originSnowflake, DateTimeOffset cutoff)
    {
        if (originSnowflake is not { } id || id == 0)
            return false;
        // Discord snowflakes encode creation time in their upper 42 bits.
        const long epoch = 1420070400000;
        var timestamp = DateTimeOffset.FromUnixTimeMilliseconds((long)(id >> 22) + epoch);
        return timestamp > cutoff;
    }
}
