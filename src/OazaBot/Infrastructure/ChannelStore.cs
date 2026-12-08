using System.Text.Json;
namespace OazaBot.Infrastructure;

public sealed class ChannelStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile HashSet<ulong> _channels;
    private readonly CommunityStore? _shared;
    public ChannelStore(string path, CommunityStore? shared = null)
    {
        _path = Path.GetFullPath(path);
        _shared = shared;
        if (shared is not null)
        {
            _channels = [];
            return;
        }
        _channels = File.Exists(_path)
            ? JsonSerializer.Deserialize<HashSet<ulong>>(File.ReadAllText(_path))
                ?? throw new InvalidDataException("Invalid channel configuration.")
            : [];
    }
    public bool Contains(ulong channelId) => _shared?.ChannelEnabled(channelId) ?? _channels.Contains(channelId);
    public ulong[] List() => _shared?.EnabledChannels() ?? _channels.Order().ToArray();
    public bool HasSharedStorage => _shared is not null;
    public async Task<bool> SetAsync(ulong channelId, bool enabled, CancellationToken ct = default, ulong actor = 0)
    {
        if (channelId == 0)
            throw new ArgumentOutOfRangeException(nameof(channelId));
        if (_shared is not null)
            return await _shared.ChangeAsync(d => { var changed = enabled ? d.EnabledChannels.Add(channelId) : d.EnabledChannels.Remove(channelId); if (changed && actor != 0) CommunityStore.RecordAdmin(d, actor, enabled ? "Włączono automatyczne wątki" : "Wyłączono automatyczne wątki", channelId.ToString()); return changed; }, ct);
        await _gate.WaitAsync(ct);
        try
        {
            var next = new HashSet<ulong>(_channels);
            if (!(enabled ? next.Add(channelId) : next.Remove(channelId)))
                return false;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(next.Order().ToArray()), ct);
                File.Move(temp, _path, overwrite: true);
                _channels = next;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return true;
        }
        finally { _gate.Release(); }
    }
}
