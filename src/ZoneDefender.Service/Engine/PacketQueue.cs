using ZoneDefender.Core.WinDivert;

namespace ZoneDefender.Service.Engine;

public record EnqueueResult(bool IsNew, bool Dropped);

public record QueuedPacket(byte[] Data, WinDivertAddress Address);

public class PacketQueue(int maxPerProcess = 500, TimeSpan? timeout = null)
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromMinutes(2);
    private readonly Dictionary<string, (List<QueuedPacket> Packets, DateTime EnqueuedAt)> _queues
        = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    public EnqueueResult Enqueue(string processPath, byte[] packet, WinDivertAddress addr)
    {
        lock (_lock)
        {
            if (!_queues.TryGetValue(processPath, out var entry))
            {
                _queues[processPath] = ([new QueuedPacket(packet, addr)], DateTime.UtcNow);
                return new EnqueueResult(IsNew: true, Dropped: false);
            }
            if (entry.Packets.Count >= maxPerProcess)
                return new EnqueueResult(IsNew: false, Dropped: true);
            entry.Packets.Add(new QueuedPacket(packet, addr));
            return new EnqueueResult(IsNew: false, Dropped: false);
        }
    }

    public List<QueuedPacket> Flush(string processPath)
    {
        lock (_lock)
        {
            if (!_queues.TryGetValue(processPath, out var entry)) return [];
            _queues.Remove(processPath);
            return new List<QueuedPacket>(entry.Packets);
        }
    }

    public bool HasPending(string processPath)
    {
        lock (_lock) return _queues.ContainsKey(processPath);
    }

    public List<string> GetTimedOut()
    {
        lock (_lock)
            return _queues
                .Where(kv => DateTime.UtcNow - kv.Value.EnqueuedAt > _timeout)
                .Select(kv => kv.Key)
                .ToList();
    }

    /// <summary>
    /// Atomically identifies timed-out process queues, removes them, and returns their packets.
    /// Use instead of GetTimedOut() + Flush() to avoid a race where a new packet
    /// arrives for the same process between the two calls.
    /// </summary>
    public List<(string ProcessPath, List<QueuedPacket> Packets)> FlushTimedOut()
    {
        lock (_lock)
        {
            var result = new List<(string, List<QueuedPacket>)>();
            var timedOutKeys = _queues
                .Where(kv => DateTime.UtcNow - kv.Value.EnqueuedAt > _timeout)
                .Select(kv => kv.Key)
                .ToList();
            foreach (var key in timedOutKeys)
            {
                var packets = new List<QueuedPacket>(_queues[key].Packets);
                _queues.Remove(key);
                result.Add((key, packets));
            }
            return result;
        }
    }
}
