namespace WpfApp4.Emu.Devices.Network;

/// <summary>
/// A virtual layer 2 switch in the memory of this process (T16 stage 5, <c>net-hub</c>): machine copies in one app exchange Ethernet frames, nothing reaches a
/// socket. It learns source MACs, sends unicast to the learned port (never back to the sender), floods broadcast, multicast and unknown unicast to the other ports.
/// Limits: a frame is 14..1518 bytes, a port queue holds 64 frames (the oldest is dropped), a port may send 5000 frames per second. Details: docs/emulation/ne2000.md.
/// </summary>
public sealed class VirtualEthernetHub
{
    public const int MinFrame = 14;
    public const int MaxFrame = 1518;
    public const int PortQueueFrames = 64;
    public const int PortFramesPerSecond = 5000;

    private readonly Lock _gate = new();
    private readonly Dictionary<int, VirtualHubPort> _ports = [];
    private readonly Dictionary<ulong, int> _macTable = [];
    private readonly HashSet<ulong> _warnedMacs = [];
    private readonly INetworkAudit _audit;
    private readonly Func<long> _clock;
    private int _nextPortId;

    public VirtualEthernetHub(string name = "default", INetworkAudit? audit = null, Func<long>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        _audit = audit ?? NullNetworkAudit.Instance;
        _clock = clock ?? (static () => Environment.TickCount64);
    }

    public string Name { get; }

    public int PortCount
    {
        get
        {
            lock (_gate)
            {
                return _ports.Count;
            }
        }
    }

    /// <summary>Frames the hub refused (wrong length, over the rate limit) since it was made.</summary>
    public long RejectedFrames => Interlocked.Read(ref _rejected);

    private long _rejected;

    public VirtualHubPort Connect()
    {
        lock (_gate)
        {
            int id = ++_nextPortId;
            var port = new VirtualHubPort(this, id, $"hub:{Name}#{id}");
            _ports[id] = port;
            return port;
        }
    }

    internal void Disconnect(int portId)
    {
        lock (_gate)
        {
            if (!_ports.Remove(portId))
            {
                return;
            }

            List<ulong>? stale = null;
            foreach ((ulong mac, int owner) in _macTable)
            {
                if (owner == portId)
                {
                    (stale ??= []).Add(mac);
                }
            }

            if (stale is not null)
            {
                foreach (ulong mac in stale)
                {
                    _macTable.Remove(mac);
                }
            }
        }
    }

    internal void Forward(VirtualHubPort source, ReadOnlySpan<byte> frame)
    {
        if (frame.Length is < MinFrame or > MaxFrame)
        {
            Interlocked.Increment(ref _rejected);
            return;
        }

        lock (_gate)
        {
            if (!_ports.ContainsKey(source.Id) || !source.TakeRate(_clock()))
            {
                if (_ports.ContainsKey(source.Id))
                {
                    Interlocked.Increment(ref _rejected);
                }

                return;
            }

            if ((frame[6] & 0x01) == 0)
            {
                ulong src = Key(frame.Slice(6, 6));
                if (_macTable.TryGetValue(src, out int previous) && previous != source.Id && _ports.ContainsKey(previous) && _warnedMacs.Add(src))
                {
                    _audit.Notice($"Hub {Name}: the MAC {Convert.ToHexString(frame.Slice(6, 6))} is used by two machine copies; give them different addresses.");
                }

                _macTable[src] = source.Id;
            }

            if ((frame[0] & 0x01) == 0 && _macTable.TryGetValue(Key(frame[..6]), out int target))
            {
                if (target != source.Id && _ports.TryGetValue(target, out VirtualHubPort? port))
                {
                    port.Enqueue(frame);
                }

                return;
            }

            foreach ((int id, VirtualHubPort port) in _ports)
            {
                if (id != source.Id)
                {
                    port.Enqueue(frame);
                }
            }
        }
    }

    private static ulong Key(ReadOnlySpan<byte> mac) =>
        ((ulong)mac[0] << 40) | ((ulong)mac[1] << 32) | ((ulong)mac[2] << 24) | ((ulong)mac[3] << 16) | ((ulong)mac[4] << 8) | mac[5];
}

/// <summary>One cable into a <see cref="VirtualEthernetHub"/>: a bounded receive queue and a frame rate limit. A copy of the machine has at most one.</summary>
public sealed class VirtualHubPort : INetworkBackend
{
    private readonly VirtualEthernetHub _hub;
    private readonly Lock _rx = new();
    private readonly Queue<byte[]> _queue = new();
    private long _windowStart;
    private int _windowCount;
    private int _disposed;

    internal VirtualHubPort(VirtualEthernetHub hub, int id, string name)
    {
        _hub = hub;
        Id = id;
        Name = name;
    }

    internal int Id { get; }

    public string Name { get; }

    public bool Connected => Volatile.Read(ref _disposed) == 0;

    /// <summary>Frames dropped because the queue was full (the oldest goes).</summary>
    public long DroppedFrames => Interlocked.Read(ref _dropped);

    private long _dropped;

    public void SendFrame(ReadOnlySpan<byte> frame)
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _hub.Forward(this, frame);
        }
    }

    public bool TryReceiveFrame(Span<byte> buffer, out int length)
    {
        lock (_rx)
        {
            if (Volatile.Read(ref _disposed) != 0 || !_queue.TryPeek(out byte[]? frame) || frame.Length > buffer.Length)
            {
                length = 0;
                return false;
            }

            frame.CopyTo(buffer);
            length = frame.Length;
            _queue.Dequeue();
            return true;
        }
    }

    public void Reset()
    {
        lock (_rx)
        {
            _queue.Clear();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _hub.Disconnect(Id);
        Reset();
    }

    internal bool TakeRate(long now)
    {
        if (now - _windowStart >= 1000)
        {
            _windowStart = now;
            _windowCount = 0;
        }

        return ++_windowCount <= VirtualEthernetHub.PortFramesPerSecond;
    }

    internal void Enqueue(ReadOnlySpan<byte> frame)
    {
        lock (_rx)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (_queue.Count >= VirtualEthernetHub.PortQueueFrames)
            {
                _queue.Dequeue();
                Interlocked.Increment(ref _dropped);
            }

            _queue.Enqueue(frame.ToArray());
        }
    }
}
