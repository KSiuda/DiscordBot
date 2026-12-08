using System.Collections.Concurrent;
namespace OazaBot.Infrastructure.Backups;

public sealed record BackupStatus(DateTimeOffset? LastAttempt = null, DateTimeOffset? LastSuccess = null, long? Bytes = null, string? Error = null);
public sealed class BackupDiagnostics
{
    private readonly ConcurrentDictionary<ulong, BackupStatus> _states = new();
    private string _mode = "initializing";
    public string Mode => Volatile.Read(ref _mode);
    public void Configure(string mode) => Volatile.Write(ref _mode, mode);
    public BackupStatus For(ulong id) => _states.GetValueOrDefault(id) ?? new();
    public void Discovered(ulong id, DateTimeOffset time) => _states.AddOrUpdate(id, new BackupStatus(LastSuccess: time), (_, s) => s.LastSuccess is null || s.LastSuccess < time ? s with { LastSuccess = time } : s);
    public void Attempt(ulong id, DateTimeOffset time) => _states.AddOrUpdate(id, new BackupStatus(LastAttempt: time), (_, s) => s with { LastAttempt = time });
    public void Success(ulong id, DateTimeOffset time, long bytes) => _states.AddOrUpdate(id, new BackupStatus(LastSuccess: time, Bytes: bytes), (_, s) => s with { LastSuccess = time, Bytes = bytes, Error = null });
    public void Failure(ulong id, string type) => _states.AddOrUpdate(id, new BackupStatus(Error: type), (_, s) => s with { Error = type });
}
