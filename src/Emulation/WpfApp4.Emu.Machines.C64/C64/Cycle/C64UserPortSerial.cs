using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Chips.C64.Cia;

namespace WpfApp4.Emu.Machines.C64.Cycle;

/// <summary>
/// What is soldered to the user port: RXD on PB0 and FLAG2, RTS PB1, DTR PB2, RI PB3, DCD PB4, CTS PB6, DSR PB7, TXD on
/// PA2; asserted is high. The UP9600 wiring adds the bridges PA2-SP1, PB0-SP2 and PB7-CNT2 (M. Steil, pagetable.com/?p=1656).
/// Advance it every machine cycle.
/// </summary>
public sealed class C64UserPortSerial : IDevice, ISerialMachinePort
{
    public const int QueueCapacity = 256; // the user port runs at 9600 baud at most; a bigger queue delays XOFF and abort

    private readonly C64CycleUserPortAdapter _port;
    private readonly Cia6526 _cia1;
    private readonly Cia6526 _cia2;
    private readonly bool _up9600;
    private readonly SerialLineUart _uart;
    private readonly Queue<byte> _incoming = new();
    private SerialDeviceLines? _lines;

    // The levels last written to the port, so that an unchanged level is not written again every cycle (-1: none yet).
    private int _lastPortB = -1, _lastFlag2 = -1;

    public C64UserPortSerial(C64CycleUserPortAdapter port, Cia6526 cia1, Cia6526 cia2, int clockHz, bool up9600)
    {
        _port = port ?? throw new ArgumentNullException(nameof(port));
        _cia1 = cia1 ?? throw new ArgumentNullException(nameof(cia1));
        _cia2 = cia2 ?? throw new ArgumentNullException(nameof(cia2));
        _up9600 = up9600;
        _uart = new SerialLineUart(clockHz);
        _uart.Received += value => FarReceived?.Invoke(value);
    }

    public string Name => _up9600 ? "C64 user port serial (UP9600)" : "C64 user port serial";

    public SerialLineSettings FarSettings
    {
        get => _uart.Settings;
        set => _uart.Settings = value;
    }

    public bool HonorRts { get; set; }

    public bool WirePlug { get; set; }

    public event Action<SerialByte>? FarReceived;

    // An input pin floats high, so an unprogrammed port shows both lines asserted, as the TTL hardware does.
    public SerialControlLines ComputerLines => new((_port.PortBPins & 0x04) != 0, (_port.PortBPins & 0x02) != 0);

    private bool Txd => _port.Pa2PinHigh && (!_up9600 || !_cia1.SerialPortOutput || _cia1.SerialOutputLevel);

    public bool TrySendToComputer(byte value)
    {
        if (_incoming.Count >= QueueCapacity) return false;
        _incoming.Enqueue(value);
        return true;
    }

    public void DiscardPending() => _incoming.Clear();

    public void SetDeviceLines(SerialDeviceLines? lines) => _lines = lines;

    public void Reset()
    {
        _uart.Reset();
        _incoming.Clear();
        _port.SetPortBInput(0xFF);
        _port.SetFlag2Input(true);
        _lastPortB = _lastFlag2 = -1;
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (!_uart.IsSending && _incoming.Count > 0 && !WirePlug && (!HonorRts || ComputerLines.Rts))
            _ = _uart.TrySend(_incoming.Dequeue());

        var txd = Txd;
        _uart.Advance(cycles, txd);
        var rxd = WirePlug ? txd : _uart.Rxd;
        var lines = _lines ?? new SerialDeviceLines(true, true, true, true);
        var portB = 0x26 | (rxd ? 0x01 : 0) | (lines.Ri ? 0x08 : 0) | (lines.Dcd ? 0x10 : 0) | (lines.Cts ? 0x40 : 0) | (lines.Dsr ? 0x80 : 0);
        if (portB != _lastPortB)
        {
            _port.SetPortBInput((byte)portB);
            _lastPortB = portB;
        }

        var flag2 = rxd ? 1 : 0;
        if (flag2 != _lastFlag2)
        {
            _port.SetFlag2Input(rxd);
            _lastFlag2 = flag2;
        }

        if (!_up9600) return;
        _port.SetSp2Input(rxd);
        // CNT2 is the PB7 pin. While PBON routes timer B there, the CIA drives the pin and the external DSR is ignored
        // (PBON deliberately ignores DSR). Otherwise the pin reads what is on it: GPIO or DSR.
        _port.SetCnt2Input(_cia2.TimerBOutputOnPortB ? _cia2.TimerBOutputLevel : (_port.PortBPins & 0x80) != 0);
    }
}
