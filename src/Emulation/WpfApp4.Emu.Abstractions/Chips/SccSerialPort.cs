namespace WpfApp4.Emu.Abstractions.Chips;

/// <summary>Byte cable on channel A of a <see cref="Scc8530"/>: transmitted bytes go out, received ones wait until the receiver takes them.</summary>
public sealed class SccSerialPort : IDisposable
{
    private const int ChannelA = 0;
    private const int ReceiveQueueCapacity = 256;
    private readonly Queue<byte> _receiveQueue = new();
    private Scc8530? _scc;
    private Func<int, byte, bool>? _tryReceive;

    public bool WirePlug { get; set; }
    public event Action<byte>? FarReceived;

    /// <summary>Plugs into a machine's SCC; <paramref name="tryReceive"/> is how that machine takes a character (false: not now).</summary>
    public void Bind(Scc8530 scc, Func<int, byte, bool> tryReceive)
    {
        ArgumentNullException.ThrowIfNull(scc);
        ArgumentNullException.ThrowIfNull(tryReceive);
        if (ReferenceEquals(_scc, scc)) return;
        Unbind();
        _scc = scc;
        _tryReceive = tryReceive;
        scc.Transmitted += OnTransmitted;
    }

    public bool TrySendToComputer(byte value)
    {
        if (_scc is null || _receiveQueue.Count >= ReceiveQueueCapacity) return false;
        _receiveQueue.Enqueue(value);
        return true;
    }

    public void PumpReceiveQueue()
    {
        while (_tryReceive is { } tryReceive && _receiveQueue.TryPeek(out byte value) && tryReceive(ChannelA, value))
            _receiveQueue.Dequeue();
    }

    public void Unbind()
    {
        if (_scc is { } scc) scc.Transmitted -= OnTransmitted;
        _scc = null;
        _tryReceive = null;
        _receiveQueue.Clear();
    }

    public void Dispose() => Unbind();

    private void OnTransmitted(int channel, byte value)
    {
        if (channel != ChannelA) return;
        if (WirePlug)
        {
            if (_receiveQueue.Count < ReceiveQueueCapacity) _receiveQueue.Enqueue(value);
            return;
        }
        FarReceived?.Invoke(value);
    }
}
