using WpfApp4.Emu.Devices.Network;

namespace WpfApp4.Emu.Devices.Network.Tests;

/// <summary>A two-ended wire for the tests: what one end sends, the other receives. It stands in for a real backend, so the card can be driven from "the network".</summary>
internal sealed class VirtualEthernetHub(string name)
{
    private readonly List<Endpoint> _ends = [];

    public string Name { get; } = name;

    public INetworkBackend Connect(string endpointName)
    {
        var end = new Endpoint(this, endpointName);
        _ends.Add(end);
        return end;
    }

    private sealed class Endpoint(VirtualEthernetHub hub, string name) : INetworkBackend
    {
        private readonly Queue<byte[]> _inbox = new();

        public string Name { get; } = name;

        public bool Connected => true;

        public void SendFrame(ReadOnlySpan<byte> frame)
        {
            foreach (var other in hub._ends)
                if (!ReferenceEquals(other, this)) other._inbox.Enqueue(frame.ToArray());
        }

        public bool TryReceiveFrame(Span<byte> buffer, out int length)
        {
            if (_inbox.Count == 0) { length = 0; return false; }
            var frame = _inbox.Dequeue();
            length = Math.Min(frame.Length, buffer.Length);
            frame.AsSpan(0, length).CopyTo(buffer);
            return true;
        }

        public void Reset() => _inbox.Clear();

        public void Dispose()
        {
        }
    }
}
