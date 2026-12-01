using System.Collections.Concurrent;

namespace WpfApp4.Emu.Machines.C64.Cartridges;

/// <summary>Wewnętrzna sieć Ethernet łącząca emulowane maszyny.</summary>
internal sealed class VirtualEthernetSwitch
{
    private readonly object _gate = new();
    private readonly Dictionary<ushort, Port> _ports = [];
    private ushort _nextId;

    public Port Connect()
    {
        lock (_gate)
        {
            if (_ports.Count == 65536)
                throw new InvalidOperationException("Brak wolnych adresów RR-Net na przełączniku.");
            ushort id = ++_nextId;
            while (_ports.ContainsKey(id)) id = ++_nextId;
            var port = new Port(this, id);
            _ports.Add(id, port);
            return port;
        }
    }

    private void Send(Port sender, ReadOnlySpan<byte> frame)
    {
        lock (_gate)
        {
            if (!_ports.TryGetValue(sender.Id, out Port? active) || active != sender) return;
            foreach (Port port in _ports.Values)
                if (!ReferenceEquals(port, sender)) port.Enqueue(frame);
        }
    }

    internal sealed class Port(VirtualEthernetSwitch network, ushort id) : IDisposable
    {
        private const int QueueLimit = 64;
        private readonly ConcurrentQueue<byte[]> _frames = new();
        private int _queued;
        private long _dropped;

        public ushort Id => id;
        public Port Reconnect()
        {
            lock (network._gate)
            {
                ObjectDisposedException.ThrowIf(!network._ports.TryGetValue(id, out Port? active) || active != this, this);
                var replacement = new Port(network, id);
                network._ports[id] = replacement;
                while (TryReceive(out _)) { }
                return replacement;
            }
        }

        public long Dropped => Interlocked.Read(ref _dropped);
        public void Send(ReadOnlySpan<byte> frame) => network.Send(this, frame);

        public bool TryReceive(out byte[]? frame)
        {
            if (!_frames.TryDequeue(out frame)) return false;
            Interlocked.Decrement(ref _queued);
            return true;
        }

        internal void Enqueue(ReadOnlySpan<byte> frame)
        {
            if (Interlocked.Increment(ref _queued) > QueueLimit)
            {
                Interlocked.Decrement(ref _queued);
                Interlocked.Increment(ref _dropped);
                return;
            }
            _frames.Enqueue(frame.ToArray());
        }

        public void Dispose()
        {
            lock (network._gate)
            {
                if (network._ports.TryGetValue(id, out Port? active) && active == this) network._ports.Remove(id);
                while (TryReceive(out _)) { }
            }
        }
    }
}
