namespace WpfApp4.Emu.Devices.Network;

/// <summary>Traffic counters of a network card; plain longs, so reading them costs nothing on the hot path.</summary>
public readonly record struct Ne2000Stats(long TxPackets, long RxPackets, long TxBytes, long RxBytes, long DroppedRxPackets);

/// <summary>
/// What the machine mapper hands to the card: where it sits on the bus and which backend it uses (<c>net-none</c>, <c>net-hub</c>, <c>net-slirp</c>). The hub and
/// the SLIRP are a cable to nowhere until the user gives consent in the panel; the consent is not part of this record.
/// </summary>
public sealed record Ne2000Config(int BasePort = 0x300, int Irq = 10, string BackendKind = NetworkBackendFactory.NetNone, string? MacAddress = null, string? HubName = null);

/// <summary>Layer 2 transport under a network card.</summary>
public interface INetworkBackend : IDisposable
{
    string Name { get; }

    /// <summary>True when frames can reach another machine or the host. The card reports it; the guest sees no difference (no link status register on the NE2000).</summary>
    bool Connected { get; }

    void SendFrame(ReadOnlySpan<byte> frame);

    bool TryReceiveFrame(Span<byte> buffer, out int length);

    void Reset();
}

/// <summary>An Ethernet cable that leads nowhere: every frame the guest sends is dropped and nothing ever arrives. The default.</summary>
public sealed class NullNetworkBackend : INetworkBackend
{
    public static NullNetworkBackend Instance { get; } = new();

    public string Name => NetworkBackendFactory.NetNone;

    public bool Connected => false;

    public void SendFrame(ReadOnlySpan<byte> frame)
    {
    }

    public bool TryReceiveFrame(Span<byte> buffer, out int length)
    {
        length = 0;
        return false;
    }

    public void Reset()
    {
    }

    public void Dispose()
    {
    }
}
