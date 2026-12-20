using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Machines.CoCo;

public sealed record CoCoSerialState(SerialLineUartState Uart, byte[] Pending, bool Rxd, bool HonorRts, bool WirePlug);

/// <summary>CoCo's software-driven RS-232 cable at the far end of PIA PA1/PB0.</summary>
public sealed class CoCoSerialPort : ISerialMachinePort
{
    private readonly SerialLineUart _uart;
    private readonly Queue<byte> _pending = new();

    public CoCoSerialPort(int clockHz)
    {
        _uart = new(clockHz);
        _uart.Received += value => FarReceived?.Invoke(value);
    }

    public SerialLineSettings FarSettings { get => _uart.Settings; set => _uart.Settings = value; }
    public bool HonorRts { get; set; }
    public bool WirePlug { get; set; }
    public SerialControlLines ComputerLines => default;
    public event Action<SerialByte>? FarReceived;
    public bool Rxd { get; private set; } = true;
    public bool TrySendToComputer(byte value)
    {
        if (_pending.Count >= 1024) return false;
        _pending.Enqueue(value);
        return true;
    }

    public void DiscardPending() => _pending.Clear();
    public void SetDeviceLines(SerialDeviceLines? lines) { }

    public CoCoSerialState CaptureState() => new(_uart.CaptureState(), _pending.ToArray(), Rxd, HonorRts, WirePlug);

    public void RestoreState(CoCoSerialState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _uart.RestoreState(state.Uart);
        _pending.Clear();
        foreach (byte value in state.Pending) _pending.Enqueue(value);
        Rxd = state.Rxd;
        HonorRts = state.HonorRts;
        WirePlug = state.WirePlug;
    }

    public void Advance(long cycles, bool txd)
    {
        if (!_uart.IsSending && _pending.TryDequeue(out byte value)) _uart.TrySend(value);
        _uart.Advance(cycles, txd);
        Rxd = WirePlug ? txd : _uart.Rxd;
    }

    public void Reset()
    {
        _pending.Clear();
        _uart.Reset();
        Rxd = true;
    }
}
