using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Modules.X68000.Services;

internal sealed class X68000SccSerialPort : IDisposable
{
    private const int ChannelA = 0;
    private const int ReceiveQueueCapacity = 256;
    private readonly Queue<byte> _receiveQueue = new();
    private X68000Machine? _machine;

    public bool WirePlug { get; set; }
    public event Action<byte>? FarReceived;

    public void Bind(X68000Machine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        if (ReferenceEquals(_machine, machine)) return;
        Unbind();
        _machine = machine;
        machine.Bus.Scc.Transmitted += OnTransmitted;
    }

    public bool TrySendToComputer(byte value)
    {
        if (_machine is null || _receiveQueue.Count >= ReceiveQueueCapacity) return false;
        _receiveQueue.Enqueue(value);
        return true;
    }

    public void PumpReceiveQueue()
    {
        if (_machine is not { } machine) return;
        while (_receiveQueue.TryPeek(out byte value) && machine.Bus.Scc.CanReceive(ChannelA))
        {
            machine.Bus.Scc.Receive(ChannelA, value);
            _receiveQueue.Dequeue();
        }
    }

    public void DiscardPending() => _receiveQueue.Clear();

    public void Unbind()
    {
        if (_machine is { } machine) machine.Bus.Scc.Transmitted -= OnTransmitted;
        _machine = null;
        DiscardPending();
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
