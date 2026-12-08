namespace OazaBot.Infrastructure;

// A stopped runtime remains available for privacy and backups. Never overlap two worker
// generations. A generation prevents queued messages from crossing a pause/resume boundary.
public sealed class GuildExecutionGate
{
    private readonly object _gate = new();
    private bool _desired, _running, _accepting;
    private long _generation;
    private int _operations;
    private TaskCompletionSource? _drain;
    public GuildExecutionGate(bool enabled = true) => _desired = enabled;
    public bool Desired
    {
        get
        {
            lock (_gate)
                return _desired;
        }
    }
    public bool Accepting
    {
        get
        {
            lock (_gate)
                return _accepting;
        }
    }
    public bool Stopped
    {
        get
        {
            lock (_gate)
                return !_running && _operations == 0;
        }
    }
    public long Generation
    {
        get
        {
            lock (_gate)
                return _generation;
        }
    }
    public void SetDesired(bool value)
    {
        lock (_gate)
        {
            _desired = value;
            if (!value)
                Close();
        }
    }
    private void Close()
    {
        if (_accepting)
        {
            _accepting = false;
            _generation++;
        }
    }
    public bool TryStart()
    {
        lock (_gate)
        {
            if (!_desired || _running || _operations != 0)
                return false;
            _running = true;
            _accepting = true;
            return true;
        }
    }
    public void StopAdmission()
    {
        lock (_gate)
            Close();
    }
    public IDisposable? TryEnter(long? generation = null)
    {
        lock (_gate)
        {
            if (!_accepting || generation is { } n && n != _generation)
                return null;
            _operations++;
            return new Lease(this);
        }
    }
    private void Exit()
    {
        lock (_gate)
        {
            _operations--;
            if (_operations == 0 && _drain is not null)
                CompleteDrain();
        }
    }

    private void CompleteDrain()
    {
        _running = false;
        var drain = _drain;
        _drain = null;
        drain?.SetResult();
    }

    public Task FinishAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            Close();
            if (_operations == 0)
            {
                CompleteDrain();
                return Task.CompletedTask;
            }

            // Cancellation abandons only the caller's wait, not the drain.
            // Admission remains closed until the final lease is released.
            _drain ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _drain.Task.WaitAsync(ct);
        }
    }

    private sealed class Lease(GuildExecutionGate gate) : IDisposable
    {
        private GuildExecutionGate? _gate = gate;
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Exit();
    }
}
