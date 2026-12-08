using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.Serial;

namespace WpfApp4.Emu.Machines.Vic20;

/// <summary>Łączy UART RS-232 z VIA1 i KERNAL-em VIC-20.</summary>
internal sealed class Vic20Rs232Binding : IDevice, IDisposable
{
    private const int DefaultBaud = 300;
    private static readonly SerialLineSettings DefaultSettings = new(DefaultBaud);

    private readonly Vic20Bus _bus;
    private readonly Vic20UserPortAdapter _port;
    private readonly SerialHostEndpoint _endpoint;
    private readonly SerialLineUart _uart;
    private readonly Queue<byte> _incoming = new();
    private readonly int _clockHz;
    private int _lastBitCycles;
    private int _lastPortB;
    private int _lastRxd;
    private bool _disposed;

    public Vic20Rs232Binding(Vic20Bus bus, Vic20UserPortAdapter port, SerialHostEndpoint endpoint, int clockHz)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(port);
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);

        _bus = bus;
        _port = port;
        _endpoint = endpoint;
        _clockHz = clockHz;
        _uart = new SerialLineUart(clockHz) { Settings = DefaultSettings };
        _uart.Received += OnUartReceived;

        _port.SetPortBInput(0xFF);
        _port.SetFlag2Input(true);
        _lastPortB = 0xFF;
        _lastRxd = 1;
    }

    public string Name => "VIC-20 RS-232 UART";

    public void Reset()
    {
        _uart.Reset();
        _uart.Settings = DefaultSettings;
        _lastBitCycles = 0;
        _incoming.Clear();
        _endpoint.Reset();
        _port.SetPortBInput(0xFF);
        _port.SetFlag2Input(true);
        _lastPortB = 0xFF;
        _lastRxd = 1;
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);

        int bitCycles = _bus.Read(0x0299) | (_bus.Read(0x029A) << 8);
        if (bitCycles >= 2 && bitCycles != _lastBitCycles)
        {
            _lastBitCycles = bitCycles;
            int baud = Math.Max(1, (int)((_clockHz + (bitCycles / 2L)) / bitCycles));
            _uart.Settings = new SerialLineSettings(baud);
        }

        while (_endpoint.TryReadInput(out byte value))
        {
            _incoming.Enqueue(value);
        }

        if (!_uart.IsSending && _incoming.TryDequeue(out byte next))
        {
            _ = _uart.TrySend(next);
        }

        _uart.Advance(cycles, _port.Pa2PinHigh);

        bool rxd = _uart.Rxd;
        byte portB = rxd ? (byte)0xFF : (byte)0xFE;
        if (portB != _lastPortB)
        {
            _port.SetPortBInput(portB);
            _lastPortB = portB;
        }

        int flag = rxd ? 1 : 0;
        if (flag != _lastRxd)
        {
            _port.SetFlag2Input(rxd);
            _lastRxd = flag;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _uart.Received -= OnUartReceived;
        Reset();
        _disposed = true;
    }

    private void OnUartReceived(SerialByte received)
    {
        if (!received.FramingError && !received.ParityError)
        {
            _endpoint.SendOutput(received.Value);
        }
    }
}
