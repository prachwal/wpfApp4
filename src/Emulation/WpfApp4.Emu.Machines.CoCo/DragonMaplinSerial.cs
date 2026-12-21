using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Motorola;

namespace WpfApp4.Emu.Machines.CoCo;

public sealed record DragonMaplinSerialState(byte Control, byte Transmitted, byte Received, byte[] ReceiveQueue,
    SerialLineUartState ComputerWire, SerialLineUartState FarWire, byte[] Incoming, byte? Holding,
    bool HonorRts, bool WirePlug, bool FramingError = false, bool ParityError = false,
    bool OverrunPending = false, bool Overrun = false);

// Maplin Dragon 32 SCIA, MC6850 at C000/C001, with a 4.8 kHz clock.
// https://www.worldradiohistory.com/UK/Mapelin/Maplin%20Electronics%201983-09.pdf#page=58
public sealed class DragonMaplinSerial : ISerialMachinePort
{
    private readonly Mc6850Acia _acia;
    private readonly SerialLineUart _computerWire = new(CoCoBus.ClockHz);
    private readonly SerialLineUart _farWire = new(CoCoBus.ClockHz);
    private readonly Queue<byte> _incoming = new();
    private byte? _holding;
    private bool _framingError, _parityError, _overrunPending, _overrun;

    public DragonMaplinSerial()
    {
        _acia = new(receiveCapacity: 1, onTransmit: value => _holding = value);
        _farWire.Settings = new(300);
        _computerWire.Received += Receive;
        _farWire.Received += value => FarReceived?.Invoke(value);
        Reset();
    }

    public SerialLineSettings FarSettings { get => _farWire.Settings; set => _farWire.Settings = value; }
    public bool HonorRts { get; set; }
    public bool WirePlug { get; set; }
    public SerialControlLines ComputerLines => new(false, ((_acia.Control >> 5) & 3) != 2);
    public event Action<SerialByte>? FarReceived;

    private void Receive(SerialByte value)
    {
        if (!_acia.TryEnqueue(value.Value))
        {
            _overrunPending = true;
            return;
        }
        _framingError = value.FramingError;
        _parityError = value.ParityError;
    }

    private byte Status => (byte)(_acia.Status | (_framingError ? 0x10 : 0) | (_overrun ? 0x21 : 0)
        | (_parityError ? 0x40 : 0) | (_overrun && _acia.RxIrqEnabled ? 0x80 : 0));

    public byte Read(int register)
    {
        if ((register & 1) == 0) return _holding.HasValue ? (byte)(Status & ~Mc6850Acia.StatusTdre) : Status;
        byte result = _acia.Read(register);
        _framingError = _parityError = false;
        _overrun = _overrunPending;
        _overrunPending = false;
        return result;
    }

    public byte Peek(int register)
    {
        if ((register & 1) == 0) return _holding.HasValue ? (byte)(Status & ~Mc6850Acia.StatusTdre) : Status;
        byte[] queue = _acia.CaptureReceiveQueue();
        return queue.Length == 0 ? _acia.ReceiveData : queue[0];
    }

    public void Write(int register, byte value)
    {
        _acia.Write(register, value);
        if ((register & 1) == 0)
        {
            if ((value & 3) == 3) Reset();
            else UpdateSettings();
        }
    }

    private void UpdateSettings()
    {
        int baud = 4800 / ((_acia.Control & 3) switch { 0 => 1, 1 => 16, _ => 64 });
        int format = (_acia.Control >> 2) & 7;
        _computerWire.Settings = new(baud, format < 4 ? 7 : 8,
            format < 4 ? ((format & 1) == 0 ? SerialParity.Even : SerialParity.Odd)
                : format < 6 ? SerialParity.None : format == 6 ? SerialParity.Even : SerialParity.Odd,
            format is 0 or 1 or 4 ? 2 : 1);
    }

    public bool TrySendToComputer(byte value)
    {
        if (_incoming.Count >= 1024) return false;
        _incoming.Enqueue(value);
        return true;
    }

    public void DiscardPending() => _incoming.Clear();
    public void SetDeviceLines(SerialDeviceLines? lines) { }

    // perf-reviewed 2026-12-20: Release, 2M Dragon cycles with Maplin idle,
    // 63.88 -> 56.83 ms by skipping idle wires; 0 B per cycle.
    public void Advance(long cycles)
    {
        // Sample both wires on the same clock, including when a CPU instruction spans a bit edge.
        while (cycles > 0)
        {
            if (_holding is null && (_incoming.Count == 0 || (HonorRts && !ComputerLines.Rts))
                && !_computerWire.IsSending && !_farWire.IsSending && !_computerWire.IsReceiving && !_farWire.IsReceiving)
                return;
            if (!_computerWire.IsSending && _holding is { } tx && _computerWire.TrySend(tx)) _holding = null;
            if (!_farWire.IsSending && (!HonorRts || ComputerLines.Rts) && _incoming.TryDequeue(out byte rx)) _farWire.TrySend(rx);
            int step = (int)Math.Min(cycles, 16);
            bool txd = _computerWire.Rxd, rxd = WirePlug ? txd : _farWire.Rxd;
            _computerWire.Advance(step, rxd);
            _farWire.Advance(step, txd);
            cycles -= step;
        }
    }

    public void Reset()
    {
        _acia.Reset();
        _computerWire.Reset();
        _farWire.Reset();
        _incoming.Clear();
        _holding = null;
        _framingError = _parityError = _overrunPending = _overrun = false;
        UpdateSettings();
    }

    public DragonMaplinSerialState CaptureState() => new(_acia.Control, _acia.LastTransmitted, _acia.ReceiveData,
        _acia.CaptureReceiveQueue(), _computerWire.CaptureState(), _farWire.CaptureState(), _incoming.ToArray(), _holding,
        HonorRts, WirePlug, _framingError, _parityError, _overrunPending, _overrun);

    public void RestoreState(DragonMaplinSerialState state)
    {
        _acia.RestoreState(state.Control, state.Transmitted, state.Received, state.ReceiveQueue);
        _computerWire.RestoreState(state.ComputerWire);
        _farWire.RestoreState(state.FarWire);
        _incoming.Clear();
        foreach (byte value in state.Incoming) _incoming.Enqueue(value);
        _holding = state.Holding;
        _framingError = state.FramingError;
        _parityError = state.ParityError;
        _overrunPending = state.OverrunPending;
        _overrun = state.Overrun;
        HonorRts = state.HonorRts;
        WirePlug = state.WirePlug;
    }
}
